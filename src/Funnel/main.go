// mydeck-funnel: MyDeck 서버(127.0.0.1:포트)를 Tailscale Funnel 공개 주소(https://….ts.net)로 내보냄.
// 폰에는 VPN이 필요 없음. 상태는 한 줄씩 JSON으로 표준 출력에 씀:
//
//	{"state":"starting"}
//	{"state":"login","url":"https://login.tailscale.com/..."}   처음 한 번 로그인
//	{"state":"enable","url":"https://login.tailscale.com/..."}  Funnel 허용이 필요함
//	{"state":"ready","url":"https://mydeck.xxx.ts.net"}
//	{"state":"error","msg":"..."}
//
// 표준 입력이 닫히면(MyDeck이 꺼지면) 같이 꺼짐.
package main

import (
	"context"
	"encoding/json"
	"flag"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/http/httputil"
	"net/url"
	"os"
	"strings"
	"sync"
	"time"

	"tailscale.com/tsnet"
)

var (
	outMu sync.Mutex
	last  string
)

func emit(state, link, msg string) {
	m := map[string]string{"state": state}
	if link != "" {
		m["url"] = link
	}
	if msg != "" {
		m["msg"] = msg
	}
	b, _ := json.Marshal(m)
	outMu.Lock()
	defer outMu.Unlock()
	if string(b) == last {
		return
	}
	last = string(b)
	fmt.Println(string(b))
}

func main() {
	dir := flag.String("dir", "", "상태 폴더")
	port := flag.Int("port", 8787, "MyDeck 서버 포트")
	name := flag.String("name", "mydeck", "Tailscale 기기 이름")
	flag.Parse()
	if *dir == "" {
		emit("error", "", "dir 필요")
		os.Exit(2)
	}
	// MyDeck이 꺼지면 같이 꺼짐
	go func() { io.Copy(io.Discard, os.Stdin); os.Exit(0) }()

	emit("starting", "", "")
	s := &tsnet.Server{Dir: *dir, Hostname: *name, Logf: func(string, ...any) {}, UserLogf: func(string, ...any) {}}
	if err := s.Start(); err != nil {
		emit("error", "", err.Error())
		os.Exit(1)
	}
	lc, err := s.LocalClient()
	if err != nil {
		emit("error", "", err.Error())
		os.Exit(1)
	}
	ctx := context.Background()

	// 로그인될 때까지
	for {
		st, err := lc.StatusWithoutPeers(ctx)
		if err == nil {
			if st.BackendState == "Running" {
				break
			}
			if st.AuthURL != "" {
				emit("login", st.AuthURL, "")
			}
		}
		time.Sleep(time.Second)
	}

	// Funnel 열기 (허용이 안 돼 있으면 허용 링크를 알려 주고 다시 시도)
	for {
		ln, err := s.ListenFunnel("tcp", ":443", tsnet.FunnelOnly())
		if err == nil {
			host := ""
			if st, _ := lc.StatusWithoutPeers(ctx); st != nil && len(st.CertDomains) > 0 {
				host = st.CertDomains[0]
			}
			emit("ready", "https://"+host, "")
			serve(ln, *port)
			return
		}
		link := ""
		if q, qerr := lc.QueryFeature(ctx, "funnel"); qerr == nil && q != nil && !q.Complete {
			link = q.URL
		}
		if link != "" {
			emit("enable", link, err.Error())
		} else {
			emit("error", "", err.Error())
		}
		time.Sleep(3 * time.Second)
	}
}

// 받은 요청을 그대로 MyDeck 서버로 넘김. 공개 주소로 온 요청이라는 표시(X-MyDeck-Funnel)와
// 실제 접속한 곳(X-Forwarded-For/Host)을 붙임 — MyDeck은 이 표시가 있으면 PC 안 요청으로 믿지 않고 PIN을 받음
func serve(ln net.Listener, port int) {
	target := &url.URL{Scheme: "http", Host: fmt.Sprintf("127.0.0.1:%d", port)}
	rp := &httputil.ReverseProxy{
		Rewrite: func(r *httputil.ProxyRequest) {
			r.SetURL(target)
			r.SetXForwarded()
			r.Out.Host = target.Host
			r.Out.Header.Set("X-MyDeck-Funnel", "1")
		},
		FlushInterval: -1, // 실시간 알림(SSE)이 바로 가게
		ErrorHandler: func(w http.ResponseWriter, r *http.Request, err error) {
			http.Error(w, "MyDeck 꺼짐", http.StatusBadGateway)
		},
	}
	srv := &http.Server{
		Handler: http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
			// 사이트 볼륨 확장·멀티뷰는 이 PC 안에서만
			if strings.HasPrefix(r.URL.Path, "/api/site/") || strings.HasPrefix(r.URL.Path, "/api/mv/") {
				http.Error(w, "forbidden", http.StatusForbidden)
				return
			}
			rp.ServeHTTP(w, r)
		}),
		ReadHeaderTimeout: 15 * time.Second,
	}
	if err := srv.Serve(ln); err != nil {
		emit("error", "", err.Error())
		os.Exit(1)
	}
}
