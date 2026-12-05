// 내 스트림덱 사이트 볼륨 — 탭들의 볼륨을 모아서 내 스트림덱(PC 프로그램)에 알려 주고, 명령을 탭에 전달
'use strict';
const URL = 'ws://127.0.0.1:8787/api/site/ws';
const SITES = ['chzzk', 'soop', 'youtube'];
const MATCH = ['*://chzzk.naver.com/*', '*://*.sooplive.co.kr/*', '*://*.sooplive.com/*', '*://www.youtube.com/*', '*://m.youtube.com/*', '*://music.youtube.com/*'];

const tabs = {};   // tabId -> {site, has, vol, muted, playing, t}
let ws = null, retry = null, sendT = null;

function connect() {
  if (ws && ws.readyState <= 1) return;
  clearTimeout(retry);
  try { ws = new WebSocket(URL); } catch (_) { ws = null; retry = setTimeout(connect, 5000); return; }
  ws.onopen = () => sendState();
  ws.onmessage = e => { let m; try { m = JSON.parse(e.data); } catch (_) { return; } if (m.type === 'cmd') command(m); };
  ws.onclose = () => { ws = null; retry = setTimeout(connect, 5000); };
  ws.onerror = () => { };
}

function summary() {
  const out = {};
  for (const s of SITES) {
    const list = Object.values(tabs).filter(t => t.site === s && t.has).sort((a, b) => b.t - a.t);
    const pick = list.find(t => t.playing) || list[0];
    out[s] = { tabs: list.length, vol: pick ? pick.vol : -1, muted: pick ? pick.muted : false };
  }
  return out;
}
function sendState() {
  clearTimeout(sendT);
  sendT = setTimeout(() => { if (ws && ws.readyState === 1) ws.send(JSON.stringify({ type: 'state', sites: summary() })); }, 80);
}

function command(m) {
  const sum = summary();
  const targets = m.site && m.site !== 'all' ? [m.site] : SITES.filter(s => sum[s].tabs > 0);
  for (const s of targets) {
    const msg = m.mode === 'mute' ? { type: 'apply', muted: !sum[s].muted } : { type: 'apply', vol: Math.max(0, Math.min(100, +m.value || 0)) };
    for (const [id, t] of Object.entries(tabs)) if (t.site === s && t.has) chrome.tabs.sendMessage(+id, msg).catch(() => { });
  }
}

chrome.runtime.onMessage.addListener((m, sender) => {
  if (m?.type !== 'report' || !sender.tab) return;
  tabs[sender.tab.id] = { site: m.site, has: !!m.has, vol: m.vol, muted: !!m.muted, playing: !!m.playing, t: Date.now() };
  sendState();
  connect();
});
chrome.tabs.onRemoved.addListener(id => { if (tabs[id]) { delete tabs[id]; sendState(); } });
chrome.tabs.onUpdated.addListener((id, info) => { if (info.status === 'loading' && info.url && tabs[id]) { delete tabs[id]; sendState(); } });

// 서비스 워커가 다시 깨어났을 때: 열려 있는 탭들에 다시 알려 달라고 함
async function rescan() {
  try {
    for (const t of await chrome.tabs.query({ url: MATCH })) chrome.tabs.sendMessage(t.id, { type: 'hello' }).catch(() => { });
  } catch (_) { }
}

// 연결 유지: 20초마다 상태를 보내고, 1분마다 깨어나서 끊겼으면 다시 연결
setInterval(() => { connect(); if (ws && ws.readyState === 1) ws.send(JSON.stringify({ type: 'state', sites: summary() })); }, 20000);
chrome.alarms.create('keep', { periodInMinutes: 1 });
chrome.alarms.onAlarm.addListener(() => connect());
chrome.runtime.onStartup.addListener(() => { connect(); rescan(); });
chrome.runtime.onInstalled.addListener(() => { connect(); rescan(); });
connect();
rescan();
