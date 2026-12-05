// 내 스트림덱 사이트 볼륨 — 유튜브 페이지 안에서 플레이어 볼륨 바꾸기
(() => {
  window.addEventListener('message', e => {
    if (e.source !== window || e.data?.__mydeck !== 'yt') return;
    const p = document.getElementById('movie_player');
    if (!p || typeof p.setVolume !== 'function') return;
    if (e.data.vol != null) { p.setVolume(e.data.vol); if (e.data.vol > 0 && p.isMuted()) p.unMute(); }
    if (e.data.muted != null) e.data.muted ? p.mute() : p.unMute();
  });
})();
