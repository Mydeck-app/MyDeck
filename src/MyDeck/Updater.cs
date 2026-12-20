using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace MyDeck
{
    /// 자동 업데이트: 깃허브 Releases 의 최신 릴리스를 보고, 새 버전이면 zip을 받아 프로그램 파일을 바꾼 뒤 다시 켬.
    /// 릴리스 만들기: 태그 = v1.2.3 (프로그램 버전과 같게), 첨부 파일 = MyDeck-portable.zip (release.ps1이 만들어 줌)
    /// data 폴더(버튼·프로필·설정)는 건드리지 않음.
    static class Updater
    {
        /// 깃허브 저장소 "계정/저장소". 프로그램 옆 update.txt 가 있으면 그 내용이 우선
        public const string DefaultRepo = "";

        public static string Repo
        {
            get
            {
                try
                {
                    var f = Path.Combine(Paths.AppDir, "update.txt");
                    if (File.Exists(f)) { var t = File.ReadAllText(f).Trim(); if (t != "") return t; }
                }
                catch { }
                return DefaultRepo;
            }
        }

        public static Version Current
        {
            get { var v = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 0); return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); }
        }

        /// 새 버전 정보 (없으면 null): version, url(zip), size, notes
        public static JsonObject Latest { get; private set; }
        /// 지금 상태: "" / 확인 중 / 최신 버전 / 새 버전 있음 / 확인 실패: … / 받는 중 n% / 설치 중 / 저장소 없음
        public static string Status { get; private set; } = "";
        public static event Action Changed;
        /// 설치 직전에 프로그램을 끄는 방법 (App이 넣어 줌)
        public static Action Quit;

        static readonly HttpClient Http = MakeHttp();
        static HttpClient MakeHttp()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("MyDeck-Updater");
            return h;
        }
        static int _busy;

        /// 설치 진행 0~100 (받기 0~90, 풀기·준비 90~100). 설치 중이 아니면 -1
        public static double Progress { get; private set; } = -1;
        static void Set(string status, double progress = double.NaN)
        {
            Status = status;
            if (!double.IsNaN(progress)) Progress = progress;
            try { Changed?.Invoke(); } catch { }
        }

        public static JsonObject Info() => new()
        {
            ["version"] = Current.ToString(3),
            ["repo"] = Repo,
            ["status"] = Status,
            ["latest"] = Latest?.DeepClone(),
        };

        internal static Version ParseVer(string tag)
        {
            var s = new string((tag ?? "").SkipWhile(c => !char.IsDigit(c)).TakeWhile(c => char.IsDigit(c) || c == '.').ToArray()).Trim('.');
            if (!Version.TryParse(s.Contains('.') ? s : s + ".0", out var v)) return null;
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }

        /// 최신 릴리스 확인. 새 버전이 있으면 true
        public static async Task<bool> Check()
        {
            var repo = Repo;
            if (repo == "" || !repo.Contains('/')) { Set("저장소 없음"); return false; }
            if (Interlocked.Exchange(ref _busy, 1) == 1) return Latest != null;
            try
            {
                Set("확인 중");
                using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
                req.Headers.Accept.ParseAdd("application/vnd.github+json");
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                using var res = await Http.SendAsync(req, cts.Token);
                if ((int)res.StatusCode == 404) { Latest = null; Set("릴리스 없음"); return false; }
                res.EnsureSuccessStatusCode();
                var j = JsonNode.Parse(await res.Content.ReadAsStringAsync()) as JsonObject;
                var ver = ParseVer(j.Str("tag_name"));
                var asset = (j?["assets"] as JsonArray)?.OfType<JsonObject>()
                    .Where(a => a.Str("name").EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(a => a.Str("name").Contains("MyDeck", StringComparison.OrdinalIgnoreCase))
                    .FirstOrDefault();
                if (ver == null || asset == null || ver <= Current) { Latest = null; Set("최신 버전"); return false; }
                Latest = new JsonObject
                {
                    ["version"] = ver.ToString(3),
                    ["url"] = asset.Str("browser_download_url"),
                    ["size"] = asset.Int("size", 0),
                    ["sha256"] = asset.Str("digest").StartsWith("sha256:") ? asset.Str("digest").Substring(7).ToLowerInvariant() : "",
                    ["notes"] = j.Str("body"),
                };
                Set("새 버전 있음");
                return true;
            }
            catch (Exception e) { Set("확인 실패: " + Short(e)); return false; }
            finally { _busy = 0; }
        }

        static string Short(Exception e) => e is TaskCanceledException ? "시간 초과" : e is HttpRequestException h && h.StatusCode != null ? $"HTTP {(int)h.StatusCode}" : e.Message.Split('\n')[0];

        /// 받아서 설치하고 다시 켬. 프로그램이 꺼지므로 이 뒤로는 돌아오지 않음 (실패하면 상태에 이유)
        public static async Task Install()
        {
            if (Latest == null && !await Check()) return;
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            var url = Latest.Str("url");
            var ver = Latest.Str("version");
            try
            {
                // 깃허브 주소만 받음
                if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https" || !(u.Host == "github.com" || u.Host.EndsWith(".githubusercontent.com")))
                    throw new Exception("받을 주소가 깃허브가 아님");
                var dir = Path.Combine(Path.GetTempPath(), "MyDeck-update");
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(dir);
                var zip = Path.Combine(dir, "update.zip");

                Set("받는 중 0%", 0);
                using (var res = await Http.GetAsync(u, HttpCompletionOption.ResponseHeadersRead))
                {
                    res.EnsureSuccessStatusCode();
                    long total = res.Content.Headers.ContentLength ?? Latest.Int("size", 0);
                    await using var src = await res.Content.ReadAsStreamAsync();
                    await using var fs = File.Create(zip);
                    var buf = new byte[1 << 16]; long got = 0; int n, lastPct = -1;
                    while ((n = await src.ReadAsync(buf)) > 0)
                    {
                        await fs.WriteAsync(buf.AsMemory(0, n));
                        got += n;
                        int pct = total > 0 ? (int)(got * 100 / total) : 0;
                        if (pct != lastPct) { lastPct = pct; Set($"받는 중 {pct}%", pct * 0.9); }
                    }
                }

                // 받은 파일이 깃허브가 알려 준 지문(SHA-256)과 같은지: 도중에 깨지거나 바뀐 파일은 설치 안 함
                var want = Latest.Str("sha256");
                if (want != "")
                {
                    string got2;
                    await using (var zs = File.OpenRead(zip)) got2 = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(zs)).ToLowerInvariant();
                    if (got2 != want) throw new Exception("받은 파일이 깨짐 (지문 다름)");
                }
                else Log.Write("업데이트: 깃허브 지문 없음, 확인 없이 설치");

                Set("설치 중", 92);
                var stage = Path.Combine(dir, "new");
                ZipFile.ExtractToDirectory(zip, stage);
                // zip 안에 폴더가 하나 더 있는 경우도 받음
                var root = File.Exists(Path.Combine(stage, "MyDeck.exe")) ? stage
                    : Directory.GetDirectories(stage).FirstOrDefault(d => File.Exists(Path.Combine(d, "MyDeck.exe")));
                if (root == null) throw new Exception("zip 안에 MyDeck.exe 없음");
                if (Directory.Exists(Path.Combine(root, "data"))) Directory.Delete(Path.Combine(root, "data"), true);   // 설정은 절대 덮어쓰지 않음

                var app = Paths.AppDir.TrimEnd('\\');
                var exe = Path.Combine(app, "MyDeck.exe");
                // 프로그램이 꺼질 때까지 기다렸다가 파일을 바꾸고 다시 켜는 작은 스크립트 (영어만: 인코딩 문제 없게)
                var ps1 = Path.Combine(dir, "apply.ps1");
                File.WriteAllText(ps1, string.Join("\r\n",
                    "param([int]$ProcId, [string]$Src, [string]$Dst, [string]$Exe, [string]$Log, [string]$Old)",
                    "try { Wait-Process -Id $ProcId -Timeout 30 -ErrorAction SilentlyContinue } catch { }",
                    "Start-Sleep -Milliseconds 700",
                    // 바꾸기 전에 지금 파일을 따로 둠 → 복사가 끝까지 안 되면 되돌림 (반쯤 바뀐 채로 켜지지 않게)
                    "robocopy $Dst $Old /E /XD data /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null",
                    "$saved = $LASTEXITCODE -lt 8",
                    "$ok = $false",
                    "for ($i = 0; $i -lt 5 -and -not $ok; $i++) {",
                    "  robocopy $Src $Dst /E /XD data /R:2 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null",
                    "  if ($LASTEXITCODE -lt 8) { $ok = $true } else { Start-Sleep -Seconds 2 }",
                    "}",
                    "$code = $LASTEXITCODE",
                    "if (-not $ok -and $saved) { robocopy $Old $Dst /E /XD data /R:3 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null }",
                    "\"$(Get-Date -Format s) copy ok=$ok code=$code restored=$((-not $ok) -and $saved)\" | Out-File -FilePath $Log -Append -Encoding utf8",
                    "Start-Process -FilePath $Exe -WorkingDirectory $Dst",
                    ""), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(Paths.Data, "update-pending.txt"), ver);

                var psi = new ProcessStartInfo("powershell.exe")
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                };
                foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", ps1,
                    "-ProcId", Environment.ProcessId.ToString(), "-Src", root, "-Dst", app, "-Exe", exe, "-Log", Path.Combine(dir, "apply.log"), "-Old", Path.Combine(dir, "old") })
                    psi.ArgumentList.Add(a);
                Set("다시 켜는 중", 100);
                await Task.Delay(600);   // 게이지가 끝까지 찬 걸 보이고 나서
                Process.Start(psi);
                Log.Write($"업데이트 설치: {Current.ToString(3)} → {ver}");
                Quit?.Invoke();
            }
            catch (Exception e)
            {
                Log.Write("업데이트 실패: " + e.Message);
                Set("설치 실패: " + Short(e), -1);
            }
            finally { _busy = 0; }
        }

        /// 켜질 때: 방금 업데이트했으면 결과 알림. 그리고 30초 뒤, 그 뒤로 6시간마다 확인
        public static void Start(Action<string> notify)
        {
            try
            {
                var f = Path.Combine(Paths.Data, "update-pending.txt");
                if (File.Exists(f))
                {
                    var want = ParseVer(File.ReadAllText(f));
                    File.Delete(f);
                    if (want != null) notify(Current >= want ? $"업데이트 완료 · v{Current.ToString(3)}" : $"업데이트 실패 · v{Current.ToString(3)} 그대로");
                }
            }
            catch { }
            if (Repo == "") return;
            _timer = new Timer(async _ =>
            {
                if (await Check()) notify?.Invoke($"새 버전 v{Latest.Str("version")} · 눌러서 설치");
            }, null, TimeSpan.FromSeconds(30), TimeSpan.FromHours(6));
        }
        static Timer _timer;
    }
}
