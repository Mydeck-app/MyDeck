// 내 스트림덱 사이트 볼륨 — 이 탭의 영상 볼륨 읽기·바꾸기
'use strict';
(() => {
  const h = location.hostname;
  const SITE = h.includes('chzzk') ? 'chzzk' : h.includes('youtube') ? 'youtube' : 'soop';

  const vids = () => [...document.querySelectorAll('video')];
  const main = () => {
    const v = vids();
    return v.find(x => !x.paused && x.readyState > 1) || v.find(x => x.currentSrc) || v[0];
  };

  let t = null;
  function report() {
    clearTimeout(t);
    t = setTimeout(() => {
      const v = main();
      try {
        chrome.runtime.sendMessage({ type: 'report', site: SITE, has: !!v, vol: v ? Math.round(v.volume * 100) : -1, muted: v ? v.muted : false, playing: v ? !v.paused : false }).catch(() => { });
      } catch (_) { }  // 확장을 다시 불러오면 예전 스크립트는 연결이 끊김
    }, 120);
  }

  function apply(m) {
    // 유튜브는 플레이어 기능으로 바꿔야 화면의 볼륨 막대와 저장값도 같이 바뀜
    if (SITE === 'youtube') window.postMessage({ __mydeck: 'yt', vol: m.vol, muted: m.muted }, location.origin);
    for (const v of vids()) {
      if (m.vol != null) { v.volume = m.vol / 100; if (m.vol > 0 && v.muted) v.muted = false; }
      if (m.muted != null) v.muted = m.muted;
    }
    report();
  }

  chrome.runtime.onMessage.addListener(m => {
    if (m?.type === 'apply') apply(m);
    if (m?.type === 'hello') report();
  });
  for (const ev of ['volumechange', 'play', 'pause', 'loadeddata', 'emptied']) document.addEventListener(ev, report, true);
  setInterval(report, 5000);
  report();
})();
