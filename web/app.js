// My Deck — 폰·아이패드 버튼판 + 편집 화면 (정품 Stream Deck 배치)
// 구조: 기기 → 프로필 → 페이지 → 키 (폴더는 키 안에 keys)
'use strict';

const qs = new URLSearchParams(location.search);
const S = {
  cfg: null, local: false, state: { on: {}, off: {}, run: {}, active: {} }, online: true, es: null,
  editorMode: qs.has('editor'), edit: qs.has('editor'),
  devId: null, profId: null, page: 0, folders: [], sub: 0, pinned: false,
  sel: null, logicTab: 'press', stateTab: 1, fontOpen: false,
  clip: null, lib: null, pushing: false, dirty: false, hashDone: false,
  dw: null, dwNew: false, placing: null, advOpen: false, varsOpen: false,   // dw: 고치는 중인 서랍 버튼 id
};
let ICONS = {};

const PALETTE = ['#262626', '#3a3a3a', '#5c5c5c', '#d9d9d9', '#9b2c2c', '#a3532a', '#8c6d1f', '#4d6b2a',
  '#2f6b4f', '#2b6266', '#2c4f7c', '#4a3f78', '#6b3a63', '#000000'];
const TEXT_PALETTE = ['#f0f0f0', '#151515', '#e89234', '#e8c547', '#7fd18b', '#6fb7e8', '#e88a8a', '#c9a3e8'];
const MV_CMDS = [['focus', '이 칸 크게 보기 · 해제'], ['solo', '이 칸만 소리'], ['mute', '이 칸 음소거 전환'], ['vol', '이 칸 볼륨'],
  ['chat', '이 칸 채팅 보기'], ['ff', '이 칸 지연 줄이기'], ['reload', '이 칸 새로고침'], ['volAll', '모든 칸 볼륨'], ['muteAll', '전체 음소거 전환'],
  ['chats', '채팅 모아보기 창'],
  ['undo', '닫은 방송 복구'], ['chatPanel', '채팅 패널 열기 · 닫기'], ['sync', '전체 싱크'], ['unfocus', '크게 보기 해제'], ['full', '크게 보는 칸 전체화면 · 해제']];
const RGB_COMMON = [['흰색', '#ffffff'], ['빨강', '#ff0000'], ['주황', '#ff6a00'], ['노랑', '#ffd000'], ['초록', '#00ff40'],
  ['하늘', '#00e0ff'], ['파랑', '#0040ff'], ['보라', '#8000ff'], ['분홍', '#ff3aa0']];
const SITES = [['all', '모든 사이트'], ['chzzk', '치지직'], ['soop', '숲'], ['youtube', '유튜브']];
const UP_DOWN_SET = [['up', '올리기'], ['down', '내리기'], ['set', '지정한 값으로']];
const ONOFF = [['toggle', '켜기 · 끄기 전환'], ['on', '켜기'], ['off', '끄기']];
const MON_INPUTS = [['15', 'DP 1'], ['16', 'DP 2'], ['17', 'HDMI 1'], ['18', 'HDMI 2'], ['19', 'HDMI 3'], ['27', 'USB-C'], ['3', 'DVI'], ['1', 'VGA']];
const MON_PRESETS = [['1', 'sRGB'], ['2', '기본'], ['5', '5000K'], ['6', '6500K'], ['8', '7500K'], ['10', '9300K'], ['11', '사용자 1'], ['12', '사용자 2']];
const STAT_SHOW = [['all', '전체 (출력·입력·CPU·GPU·RAM)'], ['cpuAll', 'CPU (사용률·온도·클럭)'], ['gpuAll', 'GPU (사용률·온도·클럭)'], ['ramAll', 'RAM (사용률·사용량·속도)'], ['drives', '드라이브 (남은·전체)'], ['power', '전력 (측정 합계·CPU·GPU)'], ['mouse', '마우스 (DPI·폴링)'], ['keyboard', '키보드 (폴링)'], ['wireless', '무선 키보드 (연결·배터리)'],
  ['output', '출력 장치'], ['input', '입력 장치'], ['cpu', 'CPU 사용률'], ['cputemp', 'CPU 온도'], ['cpuclock', 'CPU 클럭'], ['gpu', 'GPU 사용률'], ['gputemp', 'GPU 온도'],
  ['gpuclock', 'GPU 클럭'], ['ram', 'RAM 사용률'], ['net', '네트워크 속도']];
const STAT_PANELS = ['all', 'cpuAll', 'gpuAll', 'ramAll', 'drives', 'power', 'mouse', 'keyboard', 'wireless'];

// 동작 종류: [필드 이름, 라벨, 종류, 기본/선택지]
const TYPES = {
  program: { name: '열기 (프로그램·파일·폴더)', fields: [
    ['path', '경로', 'path', 'C:\\Program Files\\obs-studio\\bin\\64bit\\obs64.exe'], ['args', '실행 인수', 'text', ''],
    ['hold', '길게 누르면', 'select', [['none', '아무것도 안 함'], ['close', '닫기'], ['kill', '강제 종료']]],
    ['showRunning', '실행 중이면 초록 점 표시', 'check']], hint: '.exe, 바로가기(.lnk), 문서, 폴더' },
  close: { name: '프로그램 닫기', fields: [['process', '프로그램 (이름이나 경로)', 'text', 'obs64'], ['force', '강제 종료', 'check']] },
  url: { name: '웹사이트', fields: [['url', '주소', 'text', 'https://'], ['background', '브라우저를 열지 않고 요청만 보내기 (웹훅)', 'check']] },
  hotkey: { name: '단축키', fields: [['keys', '단축키', 'keys', 'ctrl+shift+m'], ['preset', '자주 쓰는 단축키', 'hotpreset']],
    hint: '연속 입력: <code>ctrl+k, ctrl+c</code><br>PC 버튼판은 포커스를 가져가지 않음 (사용 중인 창에 입력)' },
  trackpad: { name: '트랙패드', fields: [['sens', '속도', 'select', [['0.7', '느리게'], ['1', '보통'], ['1.4', '빠르게'], ['1.9', '아주 빠르게']]]], hint: '폰 · 태블릿에서 누르면 화면 전체가 PC 트랙패드' },
  text: { name: '텍스트', fields: [['text', '입력할 내용', 'textarea', ''], ['mode', '입력 방식', 'select', [['type', '한 글자씩 입력'], ['paste', '붙여넣기']]],
    ['enter', '끝나면 Enter 누르기', 'check']] },
  media: { name: '멀티미디어', fields: [['what', '', 'select', [['playpause', '재생 / 일시정지'], ['next', '다음 곡'], ['prev', '이전 곡'],
    ['stop', '정지'], ['mute', '음소거'], ['volup', '볼륨 +'], ['voldown', '볼륨 -']]]] },
  command: { name: '명령 실행', fields: [['command', '명령', 'text', '"%USERPROFILE%\\pc.bat" sleep'],
    ['wait', '끝날 때까지 기다리고 결과 알림 띄우기', 'check'], ['showWindow', '명령 창 보이기', 'check']],
    hint: '명령 프롬프트(cmd) 형식 · <code>%MYDECK%</code> = 프로그램 폴더' },
  system: { name: '시스템', fields: [['what', '', 'select', [['lock', 'PC 잠금'], ['monitorOff', '모니터 끄기']]]] },
  volume: { name: '컴퓨터 볼륨', fields: [['mode', '', 'select', [...UP_DOWN_SET, ['mute', '음소거 전환'], ['muteOn', '음소거'], ['muteOff', '음소거 해제']]], ['amount', '양 (%)', 'number', '2']] },
  slider: { name: '슬라이더 (끌어서 조절)', fields: [['target', '대상', 'select', [['output', '컴퓨터 볼륨'], ['mic', '마이크 볼륨'], ['site', '사이트 볼륨'],
    ['mvTile', '멀티뷰 칸 볼륨'], ['brightness', '모니터 밝기'], ['contrast', '모니터 명암']]],
    ['site', '사이트', 'siteselect'], ['slot', '멀티뷰 칸 번호', 'slotnum'], ['monitor', '모니터', 'monitorselect'], ['step', '마우스 휠 한 칸 (%)', 'number', '2']],
    hint: '누른 채 위아래로 끌어 조절 · 짧게 누르면 음소거 (밝기: 0 ↔ 원래 값)' },
  mic: { name: '마이크', fields: [['mode', '', 'select', [['toggle', '켜기/끄기 전환'], ['off', '끄기'], ['on', '켜기']]]], hint: '윈도우 기본 녹음 장치 켜기/끄기' },
  audioOut: { name: '출력 장치', fields: [['device', '장치 이름 (일부만 입력 가능)', 'device', '']] },
  audioIn: { name: '입력 장치 (마이크)', fields: [['device', '장치 이름 (일부만 입력 가능)', 'indevice', '']] },
  siteVol: { name: '사이트 볼륨', fields: [['site', '사이트', 'siteselect'], ['mode', '', 'select', [...UP_DOWN_SET, ['mute', '음소거 전환']]], ['amount', '양 (%)', 'number', '5']],
    hint: '크롬 확장 "My Deck 사이트 볼륨" 필요 · 열린 사이트 탭의 영상 볼륨 조절' },
  display: { name: '모니터 밝기·명암', fields: [['what', '', 'select', [['brightness', '밝기'], ['contrast', '명암']]],
    ['mode', '', 'select', UP_DOWN_SET], ['amount', '양 (%)', 'number', '5'], ['monitor', '모니터', 'monitorselect']] },
  rgb: { name: '조명 (OpenRGB)', fields: [['mode', '', 'select', [['color', '색 지정'], ['pick', '색 고르기 창'], ['profile', '프로필 불러오기'],
    ['next', '다음 프로필'], ['prev', '이전 프로필'], ['dark', '어둡게 전환'], ['off', '끄기'], ['sleep', '끄기 (기억해 두기)'], ['wake', '기억한 조명으로'], ['now', '지금 프로필 보기']]],
    ['color', '색', 'rgbcolor'], ['profile', '프로필', 'profileselect']], hint: 'OpenRGB 실행 및 SDK 서버 켜기 필요' },
  mv: { name: '멀티뷰', fields: [['cmd', '', 'select', MV_CMDS], ['slot', '칸 번호 (왼쪽 위부터 1, 2, 3…)', 'slotnum'],
    ['mode', '볼륨', 'mvvolmode'], ['amount', '양 (%)', 'mvamount']],
    hint: '멀티뷰 화면 열기 및 확장 팝업의 <b>My Deck 연동</b> 켜기 필요' },
  sound: { name: '소리 재생', fields: [['file', '소리 파일 (mp3, wav)', 'path', ''], ['volume', '볼륨 (%)', 'number', '100'], ['stopOthers', '재생 중인 다른 소리 멈추기', 'check']] },
  soundStop: { name: '소리 모두 멈추기', fields: [] },
  folder: { name: '폴더', fields: [], hint: '누르면 폴더 열기 · 왼쪽 위 칸: 뒤로 (길게 누르면 맨 위로) · 편집 화면: 두 번 클릭' },
  nav: { name: '페이지 이동', fields: [['to', '', 'select', [['next', '다음 페이지'], ['prev', '이전 페이지'], ['page', '정한 페이지로']]], ['page', '페이지 번호', 'pagenum']] },
  pageIndicator: { name: '페이지 번호 표시', fields: [], hint: '현재 페이지 번호 표시' },
  profile: { name: '프로필 바꾸기', fields: [['profile', '프로필', 'profsel']] },
  deck: { name: '가상 버튼판 보이기·숨기기', fields: [['device', '버튼판', 'vdeviceselect']] },
  macro: { name: '멀티 액션 (여러 동작 차례로)', fields: [['gap', '동작 사이 간격 (ms)', 'number', '0']] },
  delay: { name: '기다리기', fields: [['ms', '시간 (ms, 1000 = 1초)', 'number', '500']] },
  timer: { name: '타이머', fields: [['start', '누르면', 'select', [['pick', '시간 고르기'], ['now', '바로 시작']]], ['min', '분', 'number', '5'], ['sec', '초', 'number', '0'],
    ['again', '도는 중에 누르면', 'select', [['pause', '멈춤 · 이어서'], ['reset', '취소']]], ['sound', '끝날 때 소리 (비우면 알림음)', 'path', '']],
    hint: '길게 누르기: 취소 · 끝나면 눌러서 확인' },
  clock: { name: '시계', fields: [['show', '표시', 'select', [['time', '시:분'], ['h', '시'], ['m', '분'], ['s', '초'], ['date', '날짜'], ['dow', '요일']]],
    ['sec', '초 보이기 (시:분)', 'check'], ['h12', '12시간 (오전 · 오후)', 'check'], ['date', '날짜 · 요일 같이 (시:분)', 'check']], hint: '시 · 분 · 초를 버튼 셋에 나눠 놓으면 큰 시계' },
  calendar: { name: '달력', fields: [['show', '표시', 'select', [['today', '오늘'], ['month', '이번 달']]], ['mon', '월요일 시작', 'check']] },
  stat: { name: 'PC 상태', fields: [['show', '', 'select', STAT_SHOW]], hint: 'CPU 온도: 꺼져 있으면 버튼을 눌러 켜기 (PC에서 한 번 허용)' },
  monitor: { name: '모니터 (DDC)', fields: [
    ['what', '', 'select', [['input', '입력 전환'], ['power', '이 모니터만 끄기 · 켜기'], ['preset', '색 모드'], ['speaker', '모니터 스피커']]],
    ['input', '입력', 'select', MON_INPUTS, { what: ['input'] }],
    ['pmode', '', 'select', ONOFF, { what: ['power'] }],
    ['preset', '색 모드', 'select', MON_PRESETS, { what: ['preset'] }],
    ['mode', '', 'select', [...UP_DOWN_SET, ['mute', '음소거'], ['unmute', '음소거 해제']], { what: ['speaker'] }],
    ['amount', '양 (%)', 'number', '10', { what: ['speaker'], mode: ['up', 'down', 'set'] }],
    ['monitor', '모니터', 'monitorselect']],
    hint: '모니터 메뉴의 DDC/CI 켜기 필요 · 모니터마다 지원 기능 다름' },
  screen: { name: '화면 설정', fields: [
    ['what', '', 'select', [['refresh', '주사율'], ['resolution', '해상도'], ['hdr', 'HDR'], ['mode', '화면 모드'], ['rotate', '화면 회전'], ['dark', '다크 모드']]],
    ['cycle', '누를 때마다', 'text', '최대, 144, 60', { what: ['refresh'] }],
    ['res', '해상도', 'text', '1920x1080', { what: ['resolution'] }],
    ['res2', '다시 누르면', 'text', '', { what: ['resolution'] }],
    ['deg', '방향', 'select', [['0', '가로'], ['90', '세로'], ['180', '가로 (뒤집기)'], ['270', '세로 (뒤집기)']], { what: ['rotate'] }],
    ['smode', '', 'select', [['extend', '확장'], ['clone', '복제'], ['internal', '첫 화면만'], ['external', '두 번째 화면만']], { what: ['mode'] }],
    ['mode', '', 'select', ONOFF, { what: ['hdr', 'dark'] }],
    ['monitor', '모니터', 'monitorselect', null, { what: ['refresh', 'resolution', 'rotate', 'hdr'] }]] },
  power: { name: '전원', fields: [
    ['what', '', 'select', [['plan', '전원 모드'], ['sleep', '절전'], ['restart', '다시 시작'], ['shutdown', '시스템 종료'], ['cancel', '예약 종료 취소'], ['killHung', '응답 없는 프로그램 끝내기']]],
    ['plan', '', 'select', [['balanced', '균형'], ['high', '고성능'], ['saver', '절전']], { what: ['plan'] }],
    ['min', '몇 분 뒤 (0 = 바로)', 'number', '0', { what: ['restart', 'shutdown'] }]] },
  appVol: { name: '프로그램 볼륨', fields: [['process', '프로그램 (이름이나 경로)', 'text', 'chrome'],
    ['mode', '', 'select', [['mute', '음소거 전환'], ['muteOn', '음소거'], ['muteOff', '음소거 해제'], ...UP_DOWN_SET]],
    ['amount', '양 (%)', 'number', '10', { mode: ['up', 'down', 'set'] }]], hint: '윈도우 볼륨 믹서의 그 프로그램만' },
  appOut: { name: '프로그램 출력 장치', fields: [['process', '프로그램 (이름이나 경로)', 'text', 'chrome'], ['device', '장치 (비우면 기본 장치)', 'device', '']],
    hint: '그 프로그램 소리만 이 장치로' },
  radio: { name: '와이파이 · 블루투스', fields: [['what', '', 'select', [['bluetooth', '블루투스'], ['wifi', '와이파이']]], ['mode', '', 'select', ONOFF]],
    hint: '와이파이를 끄면 와이파이로 붙은 폰 버튼판도 끊김' },
  tool: { name: '화면 도구', fields: [['what', '', 'select', [['ocr', '글자 읽기 → 복사'], ['color', '색 고르기 → 복사'], ['topmost', '앞 창 항상 위']]]],
    hint: '글자 읽기: 끌어서 영역 · 색: 한 번 클릭 · Esc 취소' },
  none: { name: '동작 없음', fields: [] },
};
const ALL = Object.keys(TYPES).filter(t => t !== 'delay');
const HIDDEN_TYPES = ['siteVol'];   // 목록에서 숨김 (이미 만든 버튼은 그대로)
const STEP = ['program', 'close', 'url', 'hotkey', 'text', 'media', 'command', 'system', 'volume', 'mic', 'audioOut', 'audioIn', 'appVol', 'appOut', 'siteVol',
  'display', 'monitor', 'screen', 'power', 'radio', 'tool', 'rgb', 'mv', 'sound', 'soundStop', 'delay'];
const NO_REPEAT = ['clock', 'calendar', 'slider', 'rgb', 'folder', 'nav', 'pageIndicator', 'profile', 'deck', 'macro', 'none', 'timer', 'stat', 'tool', 'power', 'radio', 'screen'];
const SOURCES = [['none', '없음 (상태 1개)'], ['toggle', '누를 때마다 바뀜 (켜짐/꺼짐)'], ['micMuted', '마이크가 꺼져 있을 때'],
  ['outputMuted', '컴퓨터 소리가 음소거일 때'], ['outputDevice', '이 출력 장치를 쓰는 중일 때'], ['inputDevice', '이 입력 장치를 쓰는 중일 때'],
  ['appRunning', '프로그램이 실행 중일 때'], ['siteMuted', '사이트 소리가 음소거일 때'],
  ['mvFocus', '멀티뷰: 이 칸을 크게 보는 중'], ['mvSolo', '멀티뷰: 이 칸만 소리'], ['mvMuted', '멀티뷰: 이 칸 음소거'],
  ['mvAllMuted', '멀티뷰: 전체 음소거'], ['mvChat', '멀티뷰: 채팅 패널 열림'], ['mvFull', '멀티뷰: 전체화면'], ['mvOpen', '멀티뷰가 열려 있을 때']];
const HOT_PRESETS = [['', '고르기…'], ['ctrl+c', '복사'], ['ctrl+v', '붙여넣기'], ['ctrl+x', '잘라내기'], ['ctrl+z', '되돌리기'], ['ctrl+s', '저장'],
  ['win+shift+s', '화면 캡처 (영역)'], ['printscreen', '화면 캡처'], ['alt+tab', '창 바꾸기'], ['win+d', '바탕화면 보기'], ['alt+f4', '창 닫기'],
  ['ctrl+shift+esc', '작업 관리자'], ['win+e', '파일 탐색기'], ['win+l', 'PC 잠금'], ['win+g', 'Xbox Game Bar']];

const $ = (s, el = document) => el.querySelector(s);
const $$ = (s, el = document) => [...el.querySelectorAll(s)];
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const clone = o => JSON.parse(JSON.stringify(o));
const newId = () => Math.random().toString(16).slice(2, 12);
const getP = (o, p) => p.split('.').reduce((x, k) => x?.[k], o);
function setP(o, p, v) { const ks = p.split('.'); let x = o; for (let i = 0; i < ks.length - 1; i++) x = x[ks[i]] ??= {}; x[ks.at(-1)] = v; }
function delP(o, p) { const ks = p.split('.'); const x = getP(o, ks.slice(0, -1).join('.')) ?? (ks.length === 1 ? o : null); if (x) delete x[ks.at(-1)]; }
const svg = (name, w = 2) => ICONS[name] ? `<svg class="i" viewBox="0 0 24 24" stroke-width="${w}"><path d="${ICONS[name]}"/></svg>` : '';
const narrow = () => innerWidth < 900;

// ---------------- 구조 ----------------
const devById = (id, cfg = S.cfg) => cfg.devices.find(d => d.id === id);
const profById = (id, cfg = S.cfg) => cfg.profiles.find(p => p.id === id);
// 프로필 묶음: 버튼판마다 set(묶음 id). 같은 묶음 = 한 프로필 (PC·태블릿·폰 버튼판). 이름·자동 전환·기본은 묶음 전체에
const setOf = p => p?.set || p?.id;
const setBoards = (p, cfg = S.cfg) => cfg.profiles.filter(x => setOf(x) === setOf(p));
const baseDevs = (cfg = S.cfg) => ['virtual', 'tablet', 'phone'].map(k => cfg.devices.find(d => d.kind === k)).filter(Boolean);
const goProfile = id => api('/api/profile', { device: S.devId, profile: id }).catch(err => toast(err.message, true));   // 실제 화면도 (모든 기기가 같은 묶음으로)
const profsOf = (dev, cfg = S.cfg) => cfg.profiles.filter(p => p.device === dev);
const dev = () => devById(S.devId);
const prof = (cfg = S.cfg) => profById(S.profId, cfg) || profsOf(S.devId, cfg)[0];
const cap = () => (dev()?.cols || 5) * (dev()?.rows || 3);
const keyEntries = c => Object.entries(c?.keys || {}).filter(([p, k]) => k && !isNaN(+p)).map(([p, k]) => [+p, k]).sort((a, b) => a[0] - b[0]);
const isFolderKey = k => k?.action?.type === 'folder';

/// 지금 보는 키 묶음: 페이지 / 폴더 키 / 고정 키(편집에서 '고정' 선택 시)
function contOf(cfg = S.cfg) {
  const p = prof(cfg);
  if (!p) return { keys: {} };
  if (S.pinned) { p.pinned ??= {}; return { keys: p.pinned, _pinned: true }; }
  S.page = Math.max(0, Math.min(S.page, p.pages.length - 1));
  let c = p.pages[S.page];
  for (const fid of S.folders) {
    const k = keyEntries(c).map(x => x[1]).find(x => x.id === fid);
    if (!k) break;
    k.keys ??= {};
    c = k;
  }
  return c;
}
function folderChain() {
  const out = []; let c = prof()?.pages[S.page];
  for (const fid of S.folders) { const k = keyEntries(c).map(x => x[1]).find(x => x.id === fid); if (!k) break; out.push(k); c = k; }
  return out;
}
const inFolder = () => S.folders.length > 0 && !S.pinned;

/// 자동 폴더(멀티뷰·조명 프로필) 배치: 서버 Dyn.Place와 같은 규칙
function placeAuto(folder, dyn, cols) {
  cols = Math.max(1, cols);
  const res = [], used = new Set([0]);
  const items = (dyn?.items || []).map(x => ({ ...clone(x), ...(folder.decor || {}) }));
  const own = keyEntries(folder).map(([, k]) => clone(k));
  // 옮겨 둔 버튼은 기억한 자리에 먼저
  const fixed = folder.place || {};
  for (const b of [...items, ...own]) {
    const p = fixed[b.id];
    if (Number.isInteger(p) && p >= 1 && !used.has(p)) { used.add(p); b._pos = p; res.push(b); }
  }
  const gc = dyn?.cols || 0;
  let next = 1;
  const grid = gc > 0 && gc <= cols - 1 && items.some(x => (x.r ?? -1) >= 0 && !res.includes(x));
  if (grid) {
    let maxRow = -1;
    for (const b of items.filter(x => (x.r ?? -1) >= 0 && !res.includes(x))) {
      const pos = b.r * cols + 1 + b.c;
      if (used.has(pos)) continue;
      used.add(pos); b._pos = pos; res.push(b); maxRow = Math.max(maxRow, b.r);
    }
    next = (maxRow + 1) * cols + 1;
  }
  const take = () => { while (used.has(next)) next++; used.add(next); return next++; };
  for (const b of items.filter(x => !res.includes(x))) { b._pos = take(); res.push(b); }
  if (res.length && cols > 1) { const row = Math.floor((next - 1) / cols) + ((next - 1) % cols ? 1 : 0); next = Math.max(next, row * cols + 1); }
  for (const c of own) { if (res.includes(c)) continue; c._pos = take(); res.push(c); }
  return res.map(b => [b._pos, b]);
}

/// 화면 칸: [{pos, key, kind}] kind: key | empty | back | prev | next   (폴더가 넘치면 오른쪽 아래 두 칸이 이전·다음)
function cells() {
  const c = contOf(), d = dev(), n = cap(), cols = d?.cols || 5;
  const folder = inFolder();
  let items;
  if (folder && c.auto) items = placeAuto(c, S.state.dyn?.[c.id], cols);
  else {
    items = keyEntries(c);
    if (!folder && !S.pinned) for (const [p, k] of keyEntries({ keys: prof()?.pinned || {} })) if (!items.some(x => x[0] === p)) items.push([p, { ...k, _pinned: true }]);
  }
  const max = items.reduce((m, x) => Math.max(m, x[0]), -1) + 1;
  const out = [];
  const start = folder ? 1 : 0;
  if (!folder || max <= n || n < start + 1) {
    S.subPages = 1; S.sub = 0;
    for (let i = 0; i < n; i++) {
      if (folder && i === 0) { out.push({ pos: -1, kind: 'back' }); continue; }
      const it = items.find(x => x[0] === i);
      out.push(it ? { pos: i, key: it[1], kind: 'key' } : { pos: i, kind: 'empty' });
    }
    return out;
  }
  // 폴더가 넘치면 화면을 여러 장으로 (넘기기·아래 점으로 이동, 이전/다음 칸은 두지 않음)
  const per = n - start;
  S.subPages = Math.ceil((max - start) / per);
  S.sub = Math.max(0, Math.min(S.sub, S.subPages - 1));
  for (let s = 0; s < n; s++) {
    if (s === 0) out.push({ pos: -1, kind: 'back' });
    else { const pos = start + S.sub * per + (s - start); const it = items.find(x => x[0] === pos); out.push(it ? { pos, key: it[1], kind: 'key' } : { pos, kind: 'empty' }); }
  }
  return out;
}

// ---------------- 서버 ----------------
/// 폰에서 생긴 문제를 PC 기록(deck.log)에 남김 (같은 말은 한 번만)
const CLOG = new Set();
function clientLog(msg) {
  msg = String(msg).slice(0, 300);
  if (CLOG.has(msg) || CLOG.size > 20) return;
  CLOG.add(msg);
  api('/api/clientlog', { msg: `${dev()?.name || S.devId || '?'} · ${navigator.userAgent.match(/iPhone|iPad|Android|Windows|Mac/)?.[0] || ''} · ${msg}` }).catch(() => { });
}
async function api(path, body) {
  const opt = { credentials: 'same-origin', headers: {} };
  if (path === '/api/state' && typeof AbortSignal !== 'undefined' && AbortSignal.timeout)
    opt.signal = AbortSignal.timeout(25000);
  if (body !== undefined) {
    opt.method = 'POST'; opt.headers = { 'Content-Type': 'application/json', 'X-Deck': '1' }; opt.body = JSON.stringify(body);
    // 큰 것(설정 전체 등)은 줄여서 보냄: LTE에서 180KB → 20KB 안팎
    if (opt.body.length > 16384 && typeof CompressionStream !== 'undefined') {
      try { opt.body = await new Response(new Blob([opt.body]).stream().pipeThrough(new CompressionStream('gzip'))).arrayBuffer(); opt.headers['Content-Encoding'] = 'gzip'; } catch (_) { }
    }
  }
  const r = await fetch(path, opt);
  let j = {};
  try { j = await r.json(); } catch (_) { }
  if (r.status === 401) { showLogin(); throw Object.assign(new Error('PIN 필요'), { status: 401 }); }
  if (!r.ok) throw Object.assign(new Error(j.error || j.message || ('오류 ' + r.status)), { status: r.status, data: j });
  return j;
}

/// 폰 알림 (홈 화면 앱이 닫혀 있어도 타이머 끝 알림). https 주소 + 홈 화면 앱에서만 됨
const PUSH_OK = 'serviceWorker' in navigator && 'PushManager' in window && 'Notification' in window && window.isSecureContext;
const b64u = s => { s = s.replace(/-/g, '+').replace(/_/g, '/'); const r = atob(s + '='.repeat((4 - s.length % 4) % 4)); return Uint8Array.from(r, c => c.charCodeAt(0)); };
async function pushSubscribe(ask) {
  if (!PUSH_OK) throw new Error('이 화면에서는 알림을 못 받음');
  const perm = ask ? await Notification.requestPermission() : Notification.permission;   // 누른 순간 바로 물어야 함 (아이폰)
  if (perm !== 'granted') throw new Error('알림 허용 안 됨');
  const reg = await navigator.serviceWorker.register('/sw.js');
  await navigator.serviceWorker.ready;
  let sub = await reg.pushManager.getSubscription();
  if (!sub) { const { key } = await api('/api/push/key'); sub = await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: b64u(key) }); }
  await api('/api/push/sub', sub.toJSON());
  return sub;
}
/// 켜 둔 기기는 열 때마다 구독을 다시 알려 둠 (PC가 구독을 잃어도 다시 연결)
function pushRefresh() { if (PUSH_OK && !S.local && Notification.permission === 'granted') pushSubscribe(false).catch(() => { }); }
/// 홈 화면 앱에서 처음 화면을 누를 때 알림 허용을 한 번 물음 (아이폰은 누른 순간에만 물을 수 있음. 거절하면 다시 안 물음)
const TOUCH = matchMedia('(pointer: coarse)').matches;   // 손가락 화면 (폰·아이패드)
document.body.classList.toggle('touch', TOUCH);
const STANDALONE = matchMedia('(display-mode: standalone)').matches || navigator.standalone === true;
function pushAskOnce() {
  if (!PUSH_OK || !STANDALONE || Notification.permission !== 'default' || localStorage.getItem('pushAsked')) return;
  document.addEventListener('click', () => {
    if (S.local || Notification.permission !== 'default') return;
    localStorage.setItem('pushAsked', '1');
    pushSubscribe(true).then(() => toast('알림 켜짐')).catch(() => { });
  }, { once: true, capture: true });
}

function pickDevice() {
  const saved = localStorage.getItem('deck.dev');
  if (S.editorMode && saved && devById(saved)) return saved;
  if (!S.editorMode && saved && devById(saved) && devById(saved).kind !== 'virtual') return saved;
  const kind = S.editorMode ? 'virtual' : innerWidth < 600 ? 'phone' : 'tablet';
  return (S.cfg.devices.find(d => d.kind === kind) || S.cfg.devices[0]).id;
}

async function load() {
  try {
    const j = await api('/api/state');
    S.cfg = j.config; S.local = j.local; if (j.state) S.state = j.state;
    if (!S.devId || !devById(S.devId)) S.devId = pickDevice();
    if (!S.profId || !profById(S.profId) || profById(S.profId).device !== S.devId) S.profId = S.state.active?.[S.devId] || dev().profile;
    setOnline(true);
    if (!S.hashDone) {
      S.hashDone = true;
      const back = sessionStorage.getItem('deck.reopen');
      sessionStorage.removeItem('deck.reopen');
      if (location.hash.length > 1 || back) applyHash(false, back || undefined);
    }
    render();
    connect();
    keepAwake();
    if (!S.pushDone) { S.pushDone = true; pushRefresh(); pushAskOnce(); }
  } catch (e) {
    if (e.status !== 401) { setOnline(false); setTimeout(load, 3000); }
  }
}

/// PC 버튼판의 '편집…'에서 옴: #device=..&profile=..&page=n&folder=a,b&key=id | new=칸
function applyHash(doRender = true, from = location.hash.slice(1)) {
  const h = new URLSearchParams(from);
  if (h.get('device') && devById(h.get('device'))) S.devId = h.get('device');
  if (h.get('profile') && profById(h.get('profile'))) S.profId = h.get('profile');
  else S.profId = S.state.active?.[S.devId] || dev().profile;
  S.page = +(h.get('page') || 0); S.pinned = false;
  S.folders = (h.get('folder') || '').split(',').filter(Boolean);
  S.sel = null;
  if (h.has('key')) { const e = keyEntries(contOf()).find(x => x[1].id === h.get('key')); if (e) S.sel = e[0]; }
  if (h.has('new')) S.sel = +h.get('new');
  S.edit = true;
  if (doRender) render();
}
addEventListener('hashchange', () => { if (S.cfg && location.hash.length > 1) applyHash(); });

/// 화면 코드가 바뀌었는지 (MyDeck을 새로 깔면 폰 홈 화면 앱이 예전 코드를 계속 쓰던 것 → 다시 연결될 때 비교해서 새로고침)
const codeSig = async () => {
  const t = await Promise.all(['/app.js', '/style.css'].map(u => fetch(u, { cache: 'no-store' }).then(r => { if (!r.ok) throw new Error('version check'); return r.text(); })));
  let h = 0; for (const s of t) for (let i = 0; i < s.length; i += 7) h = (h * 31 + s.charCodeAt(i)) | 0;
  return t.map(s => s.length).join(':') + ':' + h;
};
let CODE_SIG = null;
// 켠 뒤 10초가 지나도 못 읽은 그림이 있으면 기록 (글자 자동 색이 안 맞는 원인 찾기)
setTimeout(() => { const bad = [...IMG_PIXELS].filter(([, v]) => v === 'loading' || v === 'fail').map(([u, v]) => v + ' ' + u); if (bad.length) clientLog('그림 못 읽음 ' + bad.length + '개: ' + bad.slice(0, 3).join(', ')); }, 10000);
// 첫 화면의 그림 요청과 버전 확인용 JS·CSS 다운로드가 경쟁하지 않게 한다.
setTimeout(() => codeSig().then(s => CODE_SIG = s).catch(() => { }), 12000);
async function checkCode() {
  // 편집 중이어도 손 놓고 있으면(입력 칸 · 창이 안 열림) 새로고침하고 보던 편집 화면으로 돌아옴
  const busy = () => S.dirty || S.pushing || dragging || (S.edit && (S.editorMode || $('.overlay') || document.activeElement?.matches?.('input, textarea, select')));
  if (!CODE_SIG || busy()) return;
  try {
    const s = await codeSig();
    if (!s || s === CODE_SIG || busy()) return;
    if (S.edit) sessionStorage.setItem('deck.reopen', new URLSearchParams({ device: S.devId, profile: S.profId || '', page: S.page, folder: S.folders.join(',') }));
    location.reload();
  } catch { }
}

function connect() {
  if (S.es && S.es.readyState !== 2) return;
  const es = new EventSource('/api/events');
  S.es = es;
  es.addEventListener('hello', e => { setOnline(true); checkCode(); if (S.cfg && +e.data !== S.cfg.version && !S.pushing && !S.dirty) load(); });
  es.addEventListener('config', e => { if (S.cfg && +e.data !== S.cfg.version && !S.pushing && !S.dirty) load(); });
  es.addEventListener('state', e => {
    let st; try { st = JSON.parse(e.data); } catch (_) { return; }
    if (st.dynSame) st.dyn = S.state.dyn;   // 자동 폴더 목록은 바뀔 때만 옴
    const before = S.state.active?.[S.devId];
    S.state = st;
    timerAlerts(st);
    // 스마트 프로필 등으로 이 기기의 프로필이 바뀌면 (버튼판 보기에서만) 따라감
    if (!S.edit && st.active?.[S.devId] && st.active[S.devId] !== before) { S.profId = st.active[S.devId]; S.page = 0; S.folders = []; }
    if (!dragging && !S.swiping && !document.hidden) renderGrid({ soft: true });   // 화면이 꺼져 있으면 안 그림 (켜지면 load가 다시 그림)
  });
  es.addEventListener('logout', () => { es.close(); showLogin(); });
  es.addEventListener('funnel', () => { if ($('#c-urls')) api('/api/info').then(drawConn).catch(() => { }); });
  es.onopen = () => setOnline(true);
  es.onerror = () => { setOnline(false); if (es.readyState === 2) setTimeout(() => { if (S.es === es) load(); }, 3000); };
}

document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible' && S.cfg && !S.dirty) { load(); checkCode(); } });

let wakeLock = null;
async function keepAwake() {
  if (S.editorMode || wakeLock || !('wakeLock' in navigator) || document.visibilityState !== 'visible') return;
  try { wakeLock = await navigator.wakeLock.request('screen'); wakeLock.addEventListener('release', () => wakeLock = null); } catch (_) { }
}

function setOnline(v) {
  S.online = v; const o = $('.offline'); if (o) o.hidden = v;
  const c = $('.top .acts .conn'); if (c) { c.classList.toggle('on', !!v); c.title = v ? 'PC와 연결됨' : 'PC와 연결 끊김'; }
}
/// 폰·태블릿: PC와 연결됐는지 (초록 휴대폰 / 빨간 빗금 휴대폰)
const connHTML = () => S.local ? '' : `<span class="conn ${S.online ? 'on' : ''}" title="${S.online ? 'PC와 연결됨' : 'PC와 연결 끊김'}"><svg class="i" viewBox="0 0 24 24" stroke-width="2"><path d="M8 3h8v18h-8z M11 18h2"/><path class="slash" d="M4 4l16 16"/></svg></span>`;

/// 고치기: 바로 화면에 반영하고, 잠시 뒤 서버에 저장 (정품처럼 저장 버튼 없음)
let pushTimer = null, pendingEdits = [], pushFails = 0;
function edit(mutate, { inspector = true } = {}) {
  mutate(S.cfg);
  pendingEdits.push(mutate);   // 다른 기기가 먼저 저장했으면(충돌) 새 설정에 다시 적용하려고 모아 둠
  stampDecor(S.cfg);
  S.dirty = true;
  saveStatus('저장 중');
  renderGrid();
  if (inspector) drawInspector(true);
  clearTimeout(pushTimer);
  pushTimer = setTimeout(push, 350);
}
async function push() {
  if (S.pushing) { clearTimeout(pushTimer); pushTimer = setTimeout(push, 200); return; }
  S.pushing = true; S.dirty = false;
  const body = clone(S.cfg);
  delete body.settings.pin;
  const sent = pendingEdits.length;
  try {
    const r = await api('/api/config', { config: body, baseVersion: S.cfg.version });
    S.cfg.version = r.version;
    pendingEdits.splice(0, sent); pushFails = 0;
    if (!S.dirty) saveStatus('저장됨');
  } catch (e) {
    if (e.status === 409 && await rebaseEdits()) return;
    if (e.status === 409) { saveStatus('저장 실패'); toast('다른 기기에서 변경됨 · 새로 불러옴 (방금 수정한 내용은 다시 적용 필요)', true); pendingEdits = []; S.pushing = false; await load(); return; }
    if (e.status === 401) { saveStatus('저장 실패'); return; }
    // 잠깐 끊김 등: 고친 내용은 그대로 두고 조금 있다가 다시 보냄 (2 · 4 · 8 … 30초)
    S.dirty = true; pushFails++;
    saveStatus(pushFails > 1 ? '저장 실패 · 다시 시도 중' : '저장 중');
    if (pushFails === 3) toast('PC에 저장 못 함 · 연결되면 다시 저장', true);
    clearTimeout(pushTimer); pushTimer = setTimeout(push, Math.min(30000, 1000 * 2 ** pushFails));
  } finally { S.pushing = false; }
}
/// 충돌: PC의 새 설정을 받아 아직 저장 안 된 수정을 그 위에 다시 적용하고 저장 (내 수정이 버려지지 않게)
async function rebaseEdits() {
  const redo = pendingEdits.slice();
  if (!redo.length) return false;
  try {
    const j = await api('/api/state');
    const fresh = j.config;
    redo.forEach(m => m(fresh));
    stampDecor(fresh);
    S.cfg = fresh; if (j.state) S.state = j.state;
    pendingEdits = redo; S.dirty = true; S.pushing = false;
    renderGrid(); drawInspector(true);
    clearTimeout(pushTimer); pushTimer = setTimeout(push, 50);
    return true;
  } catch (_) { return false; }
}
// 저장 안 된 수정이 있는데 창을 닫으려 하면 물어봄
addEventListener('beforeunload', e => { if (S.dirty || S.pushing) { e.preventDefault(); e.returnValue = ''; } });
/// 한 번에 저장 (설정 창 등)
async function save(mutate, extra = {}, retry = true) {
  const draft = clone(S.cfg);
  mutate(draft);
  delete draft.settings.pin;
  try {
    const r = await api('/api/config', { config: draft, baseVersion: S.cfg.version, ...extra });
    draft.version = r.version;
    draft.settings.pin = extra.newPin && S.local ? extra.newPin : S.cfg.settings.pin;
    S.cfg = draft;
    render();
    return true;
  } catch (e) {
    // 충돌: PC의 새 설정을 받아 같은 수정을 한 번 더 (먼저 저장 안 된 편집이 있으면 그것부터 합쳐짐)
    if (e.status === 409 && retry && !S.dirty && !S.pushing) {
      try { const j = await api('/api/state'); S.cfg = j.config; if (j.state) S.state = j.state; return await save(mutate, extra, false); } catch (_) { }
    }
    if (e.status === 409) { await load(); toast('다른 기기에서 변경됨 · 새로 불러옴', true); }
    else if (e.status !== 401) toast(e.message, true);
    return false;
  }
}

let toastT;
function toast(msg, err) {
  const t = $('#toast');
  t.textContent = msg; t.className = 'show' + (err ? ' err' : '');
  clearTimeout(toastT);
  toastT = setTimeout(() => t.className = '', err ? 3500 : 1800);
}

// ---------------- 키 그리기 ----------------
function lightBg(hex) {
  const m = /^#?([0-9a-f]{6})$/i.exec(hex || '');
  if (!m) return false;
  const n = parseInt(m[1], 16);
  return (0.299 * (n >> 16) + 0.587 * ((n >> 8) & 255) + 0.114 * (n & 255)) / 255 > 0.62;
}
function monVal(monitor, what) {
  const m = S.state.mon;
  if (!m) return -1;
  const node = (monitor && monitor !== 'all' && m[monitor]) || Object.values(m)[0];
  return node ? (what === 'contrast' ? node.c : node.b) ?? -1 : -1;
}
const siteVal = site => { const s = S.state.site; if (!s) return -1; const n = site && site !== 'all' ? site : ['chzzk', 'soop', 'youtube'].find(x => s[x]?.tabs > 0); return n ? s[n]?.vol ?? -1 : -1; };
const tileVal = slot => S.state.mv?.tiles?.find(t => t.slot === +slot)?.vol ?? -1;
// 방금 손으로 바꾼 값은 몇 초 동안 그대로 보여 줌 (서버 상태가 늦게 와서 예전 값으로 튀던 것)
const lvLocal = new Map(), lvKey = a => `${a?.target || 'output'}|${a?.monitor || a?.site || a?.slot || ''}`;
function levelOf(a) {
  const lo = lvLocal.get(lvKey(a));
  if (lo && Date.now() < lo.until) return lo.v;
  switch (a?.target) {
    case 'brightness': case 'contrast': return monVal(a.monitor, a.target);
    case 'mic': return S.state.micVol ?? -1;
    case 'site': return siteVal(a.site);
    case 'mvTile': return tileVal(a.slot);
    default: return S.state.vol ?? -1;
  }
}
const isSlider = k => k?.action?.type === 'slider';
/// 위아래로 끌면 바뀌는 값: 슬라이더는 그 동작, 멀티뷰 방송 버튼은 그 칸 볼륨(drag, 누르기는 그대로)
const lvAct = k => isSlider(k) ? k.action : k?.drag;
const isClock = k => ['clock', 'calendar'].includes(k?.action?.type);
const DOW_KO = ['일', '월', '화', '수', '목', '금', '토'], p2 = n => String(n).padStart(2, '0');
/// 시계 글자 (PC Labels.ClockText와 같음): show = time · h · m · s · date · dow
function clockText(a, d = new Date()) {
  if (a.type === 'calendar') return { main: String(d.getDate()), sub: `${d.getMonth() + 1}월 · ${DOW_KO[d.getDay()]}` };
  let h = d.getHours(); const ap = h < 12 ? '오전' : '오후';
  if (a.h12) h = h % 12 || 12;
  const hh = p2(h), mm = p2(d.getMinutes()), ss = p2(d.getSeconds()), date = `${d.getMonth() + 1}.${d.getDate()}`, dow = DOW_KO[d.getDay()];   // 한 칸에 들어가게 짧게
  switch (a.show) {
    case 'h': return { main: hh, sub: a.h12 ? ap : '' };
    case 'm': return { main: mm, sub: '' };
    case 's': return { main: ss, sub: '' };
    case 'date': return { main: `${d.getMonth() + 1}.${d.getDate()}`, sub: '' };
    case 'dow': return { main: DOW_KO[d.getDay()], sub: '' };
    default: return { main: hh + ':' + mm + (a.sec ? ':' + ss : ''), sub: ((a.h12 ? ap : '') + (a.date ? (a.h12 ? ' · ' : '') + date + ' ' + dow : '')).trim() };
  }
}
/// 초가 바뀌는 순간 모든 시계 버튼 글자를 같이 바꿈 (다시 그리지 않고 글자만). 날짜가 바뀌면 달력은 다시 그림
(function clockTick() {
  setTimeout(clockTick, 1000 - new Date().getMilliseconds() + 5);
  if (document.hidden) return;
  const d = new Date(), today = d.toDateString();
  if ([...document.querySelectorAll('.key[data-cal]')].some(e => e.dataset.cal !== today)) return render();
  for (const el of document.querySelectorAll('.key[data-clk]')) {
    let a; try { a = JSON.parse(el.dataset.clk); } catch { continue; }
    const t = clockText(a, d);
    const m = el.querySelector('[data-ck=main]'); if (m && m.textContent !== t.main) m.textContent = t.main;
    const s = el.querySelector('[data-ck=sub]'); if (s && s.textContent !== t.sub) s.textContent = t.sub;
  }
})();
function fillLabel(label, k) {
  if (!label || !label.includes('{')) return label;
  const a = k.action || {}, n = x => x >= 0 ? x : '-';
  const sl = isSlider(k) ? levelOf(a) : null;
  const slot = a.slot || k.state?.slot || 0;
  const tile = S.state.mv?.tiles?.find(t => t.slot === +slot);
  const mon = a.monitor && a.monitor !== 'all' ? a.monitor : '_default';
  const scr = S.state.screen?.[mon] || S.state.screen?._default;
  return label.replaceAll('{volume}', n(sl !== null && (a.target === 'output' || !a.target) ? sl : S.state.vol))
    .replaceAll('{outkind}', S.state.outKind || '스피커')
    .replaceAll('{hz}', scr?.hz > 0 ? `${scr.hz}Hz` : '-')
    .replaceAll('{res}', scr?.w > 0 && scr?.h > 0 ? `${scr.w}×${scr.h}` : '-')
    .replaceAll('{micvolume}', n(S.state.micVol)).replaceAll('{brightness}', n(monVal(a.monitor, 'brightness')))
    .replaceAll('{contrast}', n(monVal(a.monitor, 'contrast'))).replaceAll('{sitevolume}', n(siteVal(a.site)))
    .replaceAll('{tilevolume}', n(tileVal(slot))).replaceAll('{page}', String(S.page + 1)).replaceAll('{rgbnow}', S.state.rgbNow || '-')
    .replaceAll('{mvname}', slot ? (tile?.name?.trim() || `${slot}번 칸`) : '-')
    .replaceAll('{timer}', a.type === 'timer' ? timerText(k) : '-')
    .replaceAll('{output}', devNow('out') || '-').replaceAll('{input}', devNow('in') || '-')
    .replaceAll('{cpu}', n(stat('cpu'))).replaceAll('{gpu}', n(stat('gpu'))).replaceAll('{gputemp}', n(stat('gpuTemp'))).replaceAll('{ram}', n(stat('ram')))
    .replaceAll('{cputemp}', n(stat('cpuTemp'))).replaceAll('{cpuclock}', clock(stat('cpuMhz'))).replaceAll('{gpuclock}', clock(stat('gpuClock')))
    .replaceAll('{down}', speed(stat('down'))).replaceAll('{up}', speed(stat('up')));
}
// ---------- 타이머 · PC 상태 ----------
const stat = k => S.state.stat?.[k] ?? -1;
const clock = m => m < 0 ? '-' : m >= 1000 ? (m / 1000).toFixed(2) + 'GHz' : m + 'MHz';
const deg = k => stat(k) < 0 ? '-' : stat(k) + '°';
const speed = b => b < 0 ? '-' : b >= 1048576 ? (b / 1048576).toFixed(1) + ' MB/s' : b >= 1024 ? Math.round(b / 1024) + ' KB/s' : b + ' B/s';
const fmtTime = s => { s = Math.max(0, Math.ceil(s)); const h = Math.floor(s / 3600), m = Math.floor(s % 3600 / 60), x = String(s % 60).padStart(2, '0'); return h ? `${h}:${String(m).padStart(2, '0')}:${x}` : `${m}:${x}`; };
const timerSecs = a => Math.max(1, Math.min(86400, (parseInt(a.min ?? 5) || 0) * 60 + (parseInt(a.sec ?? 0) || 0)));
const timerPick = a => (a?.start ?? 'pick') === 'pick';
/// 시작할 때 쓸 시간: 고르기면 지난번 고른 시간
const timerDefault = k => (timerPick(k.action) && S.state.timerLast?.[k.id]) || timerSecs(k.action);
const timerIdle = k => { const t = S.state.timer?.[k.id]; return !t || (!t.run && t.left <= 0 && !t.done); };
function timerText(k) { const t = S.state.timer?.[k.id]; return !t ? fmtTime(timerDefault(k)) : t.done ? '완료' : fmtTime(t.left); }
// 장치의 짧은 이름: PC가 만든 표(state.devNames)에서 (규칙은 DevNames.cs 한곳에)
const devOld = n => { const m = /\((?:\d+-\s*)?(.+)\)\s*$/.exec(n || ''); return (m ? m[1] : n || '').slice(0, 18); };
const devShort = (n, kind = 'out') => S.state.devNames?.[kind]?.[n] || devOld(n);
/// 지금 쓰는 출력 · 입력 장치
const devNow = kind => { const st = S.state, n = kind === 'in' ? st.input : st.output, id = kind === 'in' ? st.inputId : st.outputId; return st.devNames?.[kind]?.[id] || devShort(n, kind); };
/// 장치 버튼 이름이 장치 이름 그대로면 짧게. 직접 적은 이름은 그대로
function devLabel(label, a) {
  if (!label || !a?.device || !['audioOut', 'audioIn'].includes(a.type)) return label;
  return label === a.device || label === devOld(a.device) ? devShort(a.device, a.type === 'audioIn' ? 'in' : 'out') : label;
}
/// 버튼 아래부터 채우는 양 (0~100, 없으면 -1)
function meterOf(k) {
  const a = k.action || {};
  if (a.type === 'timer') { const t = S.state.timer?.[k.id]; return !t ? -1 : t.done ? (t.blink ? 100 : 0) : Math.round(Math.max(0, Math.min(100, t.left * 100 / Math.max(1, t.total)))); }
  if (a.type === 'stat') { const key = { cpu: 'cpu', cpuAll: 'cpu', gpu: 'gpu', gpuAll: 'gpu', ram: 'ram', ramAll: 'ram', gputemp: 'gpuTemp', cputemp: 'cpuTemp' }[a.show]; return key ? Math.min(100, stat(key)) : -1; }
  return -1;
}
/// CPU·GPU·RAM 버튼 맨 위 작은 제품 이름
const statTitle = show => show === 'drives' ? '남은 / 전체' : show === 'power' ? '전력' : show === 'wireless' ? (S.state.stat?.wl?.name || '') : (show === 'mouse' || show === 'keyboard') ? (S.state.stat?.[show === 'mouse' ? 'mouse' : 'kbd']?.name || '') : ({ cpuAll: 'cpuName', gpuAll: 'gpuName', ramAll: 'ramName' }[show] && S.state.stat?.[{ cpuAll: 'cpuName', gpuAll: 'gpuName', ramAll: 'ramName' }[show]]) || '';
const gb = g => g >= 1000 ? (g / 1024).toFixed(1).replace(/\.0$/, '') + 'T' : Math.round(g) + 'G';
function statRows(show = 'all') {
  const p = v => v < 0 ? '-' : v + '%';
  if (show === 'drives') { const d = S.state.stat?.drives || []; return d.length ? d.map(x => [x.n, `${gb(+x.free || 0)} / ${gb(+x.total || 0)}`]) : [['-', '-']]; }
  if (show === 'mouse' || show === 'keyboard') {   // 마우스 폴링은 실제로 잼 (모든 회사), DPI는 레이저 · 로지텍, 키보드는 레이저 (값 묻기만, 설정 안 바꿈)
    const d = S.state.stat?.[show === 'mouse' ? 'mouse' : 'kbd'], nm = show === 'mouse' ? '마우스' : '키보드', hz = v => v < 0 || v == null ? '-' : v + 'Hz';
    if (!d) return [[nm, '-']];
    if (d.none) return [[nm, '지원 안 함']];
    return show === 'mouse' ? [['DPI', d.dpi === -2 ? '지원 안 함' : d.dpi < 0 ? '-' : String(d.dpi)], ['폴링', hz(d.hz)]] : [['폴링', hz(d.hz)]];
  }
  if (show === 'wireless') { const w = S.state.stat?.wl; return [['연결', w?.conn || '-'], ['배터리', w && w.bat >= 0 ? w.bat + '%' : '-']]; }
  if (show === 'power') {   // 읽을 수 있는 센서만 더함 (추정 없음)
    const c = stat('cpuW'), g = stat('gpuW');
    if (c < 0 && g < 0) return [['전력', '지원 안 함']];
    return [['측정 합계', Math.max(0, c) + Math.max(0, g) + 'W'], ['CPU', c < 0 ? '-' : c + 'W'], ['GPU', g < 0 ? '-' : g + 'W']];
  }
  if (show === 'cpuAll') return [['CPU', p(stat('cpu'))], ['온도', deg('cpuTemp')], ['클럭', clock(stat('cpuMhz'))]];
  if (show === 'gpuAll') return [['GPU', p(stat('gpu'))], ['온도', deg('gpuTemp')], ['클럭', clock(stat('gpuClock'))]];
  if (show === 'ramAll') { const s = S.state.stat || {}; return [['RAM', p(stat('ram'))], ['사용', stat('ram') < 0 ? '-' : `${(+s.ramUsed || 0).toFixed(1).replace(/\.0$/, '')}/${Math.round(+s.ramTotal || 0)}G`], ['속도', stat('ramMts') < 0 ? '-' : stat('ramMts') + 'MT']]; }
  const g = stat('gpu'), gt = stat('gpuTemp'), ct = stat('cpuTemp'), r = stat('ram');
  return [['출력', devNow('out') || '-'], ['입력', devNow('in') || '-'], ['CPU', stat('cpu') < 0 ? '-' : stat('cpu') + '%' + (ct > 0 ? ` ${ct}°` : '')],
    ['GPU', g < 0 ? '-' : g + '%' + (gt >= 0 ? ` ${gt}°` : '')], ['RAM', r < 0 ? '-' : r + '%']];
}
/// 값 자동 표시: 슬라이더는 이름 뒤에 지금 값, 멀티뷰 칸 버튼은 이름이 비면 방송인, 페이지 번호는 번호.
/// 이름에 {…}를 직접 넣은 경우는 그대로 (예전 방식)
const AUTO_TOK = { '': '{volume}', output: '{volume}', mic: '{micvolume}', site: '{sitevolume}', mvTile: '{tilevolume}', brightness: '{brightness}', contrast: '{contrast}' };
const MV_SLOT_CMDS = ['focus', 'solo', 'mute', 'vol', 'chat', 'ff', 'reload'];
function autoLabel(label, k) {
  label = String(label ?? '');
  if (label.includes('{')) return label;
  const a = k.action || {};
  if (a.type === 'pageIndicator') return label || '{page}';
  if (a.type === 'slider') {
    const tg = a.target || '';
    const t = AUTO_TOK[tg];
    if (!t) return label;
    const head = label || (tg === 'mvTile' ? '{mvname}' : tg === 'mic' ? '마이크 볼륨' : (tg === '' || tg === 'output') ? '{outkind} 볼륨' : '');
    return (head ? head + ' ' : '') + t + '%';
  }
  if (a.type === 'screen') {
    const what = a.what || 'refresh';
    if (what === 'refresh') return (label ? label + ' ' : '') + '{hz}';
    if (what === 'resolution') return (label ? label + ' ' : '') + '{res}';
  }
  if (a.type === 'mv' && MV_SLOT_CMDS.includes(a.cmd) && !label) return '{mvname}';
  if (a.type === 'rgb' && a.mode === 'now') return label ? label + ' {rgbnow}' : '{rgbnow}';
  if (a.type === 'timer') return label ? label + ' {timer}' : '{timer}';
  if (a.type === 'stat') {
    const w = (head, tok) => { const h = label || head; return h ? h + ' ' + tok : tok; };
    return ({ output: w('', '{output}'), input: w('', '{input}'), cpu: w('CPU', '{cpu}%'), gpu: w('GPU', '{gpu}%'), gputemp: w('GPU', '{gputemp}°'),
      ram: w('RAM', '{ram}%'), net: '↓ {down}\n↑ {up}', cputemp: w('CPU', '{cputemp}°'), cpuclock: w('CPU', '{cpuclock}'), gpuclock: w('GPU', '{gpuclock}') })[a.show || 'all'] || '';
  }
  return label;
}
/// 설정 창 제목·서랍 목록용 이름: 적힌 이름, 없으면 하는 일로
const SLIDER_NAMES = { '': '컴퓨터 볼륨', output: '컴퓨터 볼륨', mic: '마이크 볼륨', site: '사이트 볼륨', mvTile: '멀티뷰 칸 볼륨', brightness: '밝기', contrast: '명암' };
function keyName(k) {
  const raw = String(k.label || '').replace(/\{\w+\}%?/g, '').replace(/\s+/g, ' ').trim();
  const a = k.action || {};
  if (raw) return raw;
  if (a.type === 'slider') return SLIDER_NAMES[a.target || ''] || '슬라이더';
  if (a.type === 'program' && a.path) return a.path.split(/[\/]/).pop().replace(/\.[^.]+$/, '');
  return TYPES[a.type]?.name || '버튼';
}
function look(k, forceOn) {
  const on = forceOn ?? !!(k.state && S.state.on?.[k.id]);
  let { icon = '', image = '', color = '', label = '' } = k;
  if (k.color === undefined) color = '#262626';
  const st = k.state;
  if (on && st) {
    if (st.icon) icon = st.icon;   // 상태 2 아이콘은 그림이 없을 때만 보임 (넣은 그림은 그대로)
    if (st.image) image = st.image;
    if (st.color) color = st.color;
    if (st.label) label = st.label;
  }
  if (!(on && st?.label)) label = autoLabel(devLabel(label, k.action), k);
  return { icon, image, color, label: fillLabel(String(label), k), on };
}

// ---------------- 꾸미기 효과 ----------------
/// fx: '' | glass(유리) | bevel(입체) | glow(빛남) | frost(흐린 반투명) | glassin(유리 속) lens(렌즈) ice(얼음) gel(젤) acrylic(아크릴) gem(보석)
/// keyOpacity(버튼 전체 투명도) blur(뒤 흐림) radius(둥글기 %) shadow(그림자·빛 세기) border(테두리 두께) borderColor
const isHex = c => /^#[0-9a-f]{6}$/i.test(c || '');
const hexA = (h, a) => `rgba(${parseInt(h.slice(1, 3), 16)},${parseInt(h.slice(3, 5), 16)},${parseInt(h.slice(5, 7), 16)},${a})`;
const clampN = (v, a, b, d = 0) => { const n = +v; return Number.isFinite(n) ? Math.max(a, Math.min(b, n)) : d; };
// 리퀴드 글래스: docs\리퀴드 시안.html 의 WebGL 셰이더를 그대로 씀 (PC 버튼판 LiquidGpu.cs 와 같은 식)
//  두께 29 · 휘는 세기 33 · 테두리 빛 100 은 사용자가 시안에서 맞춘 값.
//  버튼마다 <canvas class="klq">에 그림: 버튼판 배경 + 버튼 속 그림을 가장자리에서 굴절, RGB 갈라짐, 테두리 빛, 위아래 명암.
//  그림의 평평한 가운데는 원래 <img>를 그대로 보여 줌(움짤이 그대로 움직이게) → 셰이더는 그 자리에 배경만 깔고 가장자리로 갈수록 그림을 이어 받음.
const LQ_BEV = 0.19, LQ_STR = 0.14, LQ_LIT = 1;   // 기본값 = 사용자가 맞춘 값 (PC 버튼판 19 · 14 · 100)
const LQ_FS = `precision highp float;
uniform sampler2D bg, tx; uniform vec2 texel; uniform float detail; uniform vec2 res; uniform vec4 rc, bgM, imM, bgClip; uniform vec3 base;
uniform float rad, hasImg, hasBg, bgo, io, bev, str, lit, edge, hole;
float sdf(vec2 p){ vec2 h = rc.zw * .5; vec2 q = abs(p - rc.xy - h) - h + rad; return length(max(q, 0.)) + min(max(q.x, q.y), 0.) - rad; }
vec3 back(vec2 p){
  vec3 b = base;
  if (hasBg > .5) {
    p = clamp(p, bgClip.xy, bgClip.zw);   // 버튼판 바깥은 배경 가장자리를 늘려 씀 (예전엔 검은 바닥이 비쳤음)
    vec4 c = texture2D(bg, clamp(p * bgM.xy + bgM.zw, .001, .999));
    b = b * (1. - c.a * bgo) + c.rgb * bgo;
  }
  return b;
}
vec3 scene(vec2 p){
  vec3 b = back(p);
  if (hasImg < .5) return b;
  vec2 uv = clamp(p * imM.xy + imM.zw, 0., 1.);
  vec4 c = texture2D(tx, uv);
  // 확대된 정지 사진의 평평한 중앙에서만 약하게 선명도를 보정한다.
  if (detail > 0. && sdf(p) < -rc.z * bev && c.a > .99) {
    vec2 dx = vec2(texel.x, 0.), dy = vec2(0., texel.y);
    vec4 avg = .25 * (texture2D(tx, uv + dx) + texture2D(tx, uv - dx)
                    + texture2D(tx, uv + dy) + texture2D(tx, uv - dy));
    float fade = smoothstep(0., .08 * rc.z, -sdf(p) - rc.z * bev);
    c.rgb = clamp(c.rgb + clamp(c.rgb - avg.rgb, -.12, .12) * detail * fade * step(.99, avg.a), 0., c.a);
  }
  float w = rc.z * bev, o = io * (hole > .5 ? 1. - smoothstep(w * .75, w, -sdf(p)) : 1.);
  vec3 inside = b * (1. - c.a * o) + c.rgb * o;
  return mix(inside, b, smoothstep(-rc.z * bev * .2, rc.z * bev * .6, sdf(p)));
}
void main(){
  vec2 p = vec2(gl_FragCoord.x, res.y - gl_FragCoord.y);
  float d = sdf(p);
  if (d > .75) { gl_FragColor = vec4(0.); return; }
  float w = rc.z * bev;
  // 가운데 평평한 곳: 휘지 않고 테두리 빛 · 명암도 0 → 장면을 한 번만 읽음 (결과는 똑같음, 예전엔 5번)
  if (d <= -w && d <= -edge) {
    vec3 c0 = scene(p);
    if (hasImg < .5) c0 = mix(c0, vec3(1.), .05);
    gl_FragColor = vec4(c0, 1.);
    return;
  }
  float e = 1.;
  vec2 n = normalize(vec2(sdf(p + vec2(e, 0.)) - sdf(p - vec2(e, 0.)), sdf(p + vec2(0., e)) - sdf(p - vec2(0., e))) + 1e-5);
  float k = 1. - clamp(-d / w, 0., 1.);
  float bend = w * str * pow(k, 2.2);
  vec3 col;
  col.r = scene(p + n * bend * .955).r;
  col.g = scene(p + n * bend).g;
  col.b = scene(p + n * bend * 1.045).b;
  if (hasImg < .5) col = mix(col, vec3(1.), .05);
  float facing = dot(n, normalize(vec2(-.55, -.83)));
  float rim = smoothstep(-edge, 0., d) * (pow(max(facing, 0.), 2.) + .3 * pow(max(-facing, 0.), 2.) + .12);
  float glow = pow(k, 3.) * pow(abs(facing), 3.) * .18;
  float L = (rim * 1.2 + glow) * lit;
  // 테두리 빛 색(장면 두 번 더 읽음)은 빛이 보일 만큼일 때만 (1/255 아래는 건너뜀)
  if (L > .002) {
    vec3 tint = (scene(p - n * w * .6) + scene(p + n * w * 1.2)) * .5;
    col += mix(tint * 1.5 + .15, vec3(1.), .45) * L;
  }
  col *= 1. - .10 * pow(k, 2.) * max(-n.y, -.2) * -1.;
  float a = 1. - smoothstep(-.75, .75, d);
  gl_FragColor = vec4(col * a, a);
}`;
let LQG = null;   // 같이 쓰는 WebGL 하나 (버튼마다 만들면 브라우저 한도를 넘음)
function lqGL() {
  if (LQG !== null) return LQG;
  try {
    const cv = document.createElement('canvas');
    const gl = cv.getContext('webgl', { premultipliedAlpha: true, antialias: false, preserveDrawingBuffer: true });
    if (!gl) throw new Error('webgl 없음');
    const sh = (type, src) => { const s = gl.createShader(type); gl.shaderSource(s, src); gl.compileShader(s); if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s)); return s; };
    const pr = gl.createProgram();
    gl.attachShader(pr, sh(gl.VERTEX_SHADER, 'attribute vec2 a; void main(){ gl_Position = vec4(a, 0., 1.); }'));
    gl.attachShader(pr, sh(gl.FRAGMENT_SHADER, LQ_FS));
    gl.linkProgram(pr);
    if (!gl.getProgramParameter(pr, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(pr));
    gl.useProgram(pr);
    gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
    const U = {}; for (const n of ['bg', 'tx', 'texel', 'detail', 'res', 'rc', 'bgM', 'imM', 'bgClip', 'base', 'rad', 'hasImg', 'hasBg', 'bgo', 'io', 'bev', 'str', 'lit', 'edge', 'hole']) U[n] = gl.getUniformLocation(pr, n);
    gl.uniform1i(U.bg, 0); gl.uniform1i(U.tx, 1);
    const empty = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, empty);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    LQG = { gl, cv, U, empty, tex: new Map(), imgs: new Map() };
    cv.addEventListener('webglcontextlost', e => {
      e.preventDefault();
      if (LQG?.cv !== cv) return;
      document.querySelectorAll('canvas.klq').forEach(c => liquidFallback(c.parentElement));
    });
    cv.addEventListener('webglcontextrestored', () => {
      if (LQG?.cv !== cv) return;
      LQG = null;
      lqPlace(document);
    });
  } catch (e) { console.warn('리퀴드 WebGL 못 씀', e); LQG = false; }
  return LQG;
}
const lqAnim = src => /\.(gif|webp|apng)(\?|$)/i.test(src || '');
// 최근에 사용한 배경과 아이콘을 유지한다. 현재 그리는 두 텍스처는 함께 남겨 둔다.
function lqRecent(map, key) {
  const value = map.get(key);
  if (value) { map.delete(key); map.set(key, value); }
  return value;
}
function lqStore(key, value, pixels) {
  const { gl, tex } = LQG;
  value.pixels = pixels;
  tex.set(key, value);
  LQG.pixels = (LQG.pixels || 0) + pixels;
  while (tex.size > 2 && (tex.size > 80 || LQG.pixels > 24 * 1024 * 1024)) {
    const [old, entry] = tex.entries().next().value;
    tex.delete(old);
    LQG.pixels -= entry.pixels;
    gl.deleteTexture(entry.t);
  }
}
function lqTex(src, el) {
  const { gl, tex } = LQG;
  let t = lqRecent(tex, src);
  // 한 번 갱신하는 동안 같은 움직이는 배경은 한 번만 업로드한다.
  if (t && (!t.anim || (lqBatch && t.batch === lqBatch))) return t;
  if (!el?.complete || !el.naturalWidth) return null;
  if (!t) {
    t = { t: gl.createTexture(), w: el.naturalWidth, h: el.naturalHeight, anim: lqAnim(src) };
    gl.bindTexture(gl.TEXTURE_2D, t.t);
    for (const [a, b] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D, a, b);

  } else gl.bindTexture(gl.TEXTURE_2D, t.t);
  try { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, el); }
  catch { if (!tex.has(src)) gl.deleteTexture(t.t); return null; }
  t.batch = lqBatch;
  if (!tex.has(src)) lqStore(src, t, t.w * t.h);
  return t;
}
/// 배경 그림 (주소별로 한 번 불러 둠, 다 불러오면 리퀴드 버튼을 다시 그림)
function lqBgImg(src) {
  const images = LQG.imgs;
  let im = lqRecent(images, src);
  if (!im) {
    im = new Image(); im.onload = () => lqPlace(document); im.src = src; images.set(src, im);
    if (images.size > 24) {
      const [old, image] = images.entries().next().value;
      image.onload = null; images.delete(old);
    }
  }
  return im;
}
/// 리퀴드 흐림: 배경을 한 번 흐리게 만들어 둠 (작게 줄여 흐린 뒤 늘려 씀 → 셰이더는 그대로 한 번 읽음)
function lqBlurTex(src, im, bt, r) {
  const { gl, tex } = LQG, key = src + '#b' + r;
  let t = lqRecent(tex, key);
  if (t) return t;
  const sc = Math.min(1, 6 / r), cw = Math.max(2, Math.ceil(bt.w * sc)), ch = Math.max(2, Math.ceil(bt.h * sc)), pad = Math.ceil(r * sc * 2);
  const c = document.createElement('canvas'); c.width = cw; c.height = ch;
  const g = c.getContext('2d');
  g.filter = `blur(${(r * sc).toFixed(1)}px)`;   // 안 되는 브라우저는 줄였다 늘리는 것만으로 흐려짐
  g.drawImage(im, -pad, -pad, cw + pad * 2, ch + pad * 2);   // 가장자리가 어두워지지 않게 조금 넘치게
  t = { t: gl.createTexture(), w: bt.w, h: bt.h };
  gl.bindTexture(gl.TEXTURE_2D, t.t);
  for (const [a, b] of [[gl.TEXTURE_MIN_FILTER, gl.LINEAR], [gl.TEXTURE_MAG_FILTER, gl.LINEAR], [gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE], [gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE]]) gl.texParameteri(gl.TEXTURE_2D, a, b);
  try { gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, c); } catch { gl.deleteTexture(t.t); return null; }
  lqStore(key, t, cw * ch);
  return t;
}
const lqHoles = new Map();
/// 그림 가운데만 보이게 하는 가림 (셰이더의 1 - hole 과 꼭 맞물림)
function lqHole(W, H, rad, bev = LQ_BEV) {
  const key = W + 'x' + H + 'r' + rad + 'b' + bev;
  let u = lqHoles.get(key);
  if (u) return u;
  const c = document.createElement('canvas'); c.width = W; c.height = H;
  const g = c.getContext('2d'), im = g.createImageData(W, H), w = W * bev;
  const ss = (a, b, x) => { const t = Math.min(1, Math.max(0, (x - a) / (b - a))); return t * t * (3 - 2 * t); };
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
    const qx = Math.abs(x + .5 - W / 2) - W / 2 + rad, qy = Math.abs(y + .5 - H / 2) - H / 2 + rad;
    const d = Math.hypot(Math.max(qx, 0), Math.max(qy, 0)) + Math.min(Math.max(qx, qy), 0) - rad;
    im.data[(y * W + x) * 4 + 3] = 255 * ss(w * .75, w, -d);
  }
  g.putImageData(im, 0, 0);
  u = c.toDataURL(); lqHoles.set(key, u);
  return u;
}
let lqBase = null;
/// 리퀴드 버튼 하나를 셰이더로 그림
function liquidFallback(k) {
  const cv = k?.querySelector(':scope > canvas.klq');
  if (!cv) return;
  lqMoving.delete(cv);
  cv.hidden = true;
  k.classList.remove('lqimg');
  k.classList.add('lqfallback');
}
function lqKey(k, fast = false) {
  try { drawLiquidKey(k, fast); }
  catch { liquidFallback(k); }
}
function drawLiquidKey(k, fast) {
  const cv = k.querySelector(':scope > canvas.klq'), G = lqGL();
  if (!cv || k.classList.contains('ghostkey')) return;   // 들고 있는 버튼은 들 때 그림 그대로
  if (!G || G.gl.isContextLost()) return liquidFallback(k);
  const { gl, U } = G;
  // fast(넘기는 중): 크기·스타일·자리는 처음 읽은 값을 그대로 씀 (매 장면 버튼마다 다시 계산하면 폰에서 프레임이 떨어짐)
  const c0 = fast && k._lqc;
  const W = c0 ? c0.W : k.offsetWidth, H = c0 ? c0.H : k.offsetHeight;
  if (W < 8 || H < 8) return;
  // 사진은 화면의 실제 픽셀에 맞춘다. 빈 유리와 전환 중인 배경은 낮은 비용으로 유지한다.
  const img = k.classList.contains('cover') ? k.querySelector('.ico img') : null;
  const photo = img && !lqAnim(img.currentSrc || img.src);
  const limit = photo ? Math.min(4, 768 / Math.max(W, H)) : 2;
  const dpr = Math.min(devicePixelRatio || 1, fast ? (photo ? 2 : 1) : limit, 768 / Math.max(W, H));
  const w = Math.round(W * dpr), h = Math.round(H * dpr);
  if (G.cv.width !== w || G.cv.height !== h) { G.cv.width = w; G.cv.height = h; }
  gl.viewport(0, 0, w, h);
  let ks = c0?.ks;
  if (!ks) {
    const cs = getComputedStyle(k), v = { r: cs.borderTopLeftRadius };
    for (const n of ['--lqbev', '--lqstr', '--lqlit', '--lqbl', '--iz', '--ixn', '--iyn', '--io']) v[n] = cs.getPropertyValue(n);
    ks = { borderTopLeftRadius: v.r, getPropertyValue: n => v[n] ?? '' };
  }
  const rad = Math.min(parseFloat(ks.borderTopLeftRadius) || 0, W / 2);
  lqBase ??= (getComputedStyle(document.body).backgroundColor.match(/\d+/g) || [20, 20, 20]).slice(0, 3).map(v => v / 255);
  gl.uniform2f(U.res, w, h); gl.uniform4f(U.rc, 0, 0, w, h); gl.uniform1f(U.rad, rad * dpr);
  gl.uniform3f(U.base, ...lqBase);
  const num = (n, d) => { const v = parseFloat(ks.getPropertyValue(n)); return Number.isFinite(v) ? v : d; };   // 버튼판 설정의 두께·휘는 세기·테두리 빛
  const bev = num('--lqbev', LQ_BEV);
  gl.uniform1f(U.bev, bev); gl.uniform1f(U.str, num('--lqstr', LQ_STR)); gl.uniform1f(U.lit, num('--lqlit', LQ_LIT));
  gl.uniform1f(U.edge, 1.5 * (w / .28) / 500);
  // 바닥: 버튼판 배경 (꽉 채우기, 버튼판 자리 기준)
  const grid = k.closest('.grid');
  let bt = null;
  if (grid?._bg) {
    const src = grid._bg.replace(/^url\(["']?|["']?\)$/g, '');
    const im = lqBgImg(src); bt = lqTex(src, im);
    if (bt) {
      let x = 0, y = 0, e = k;
      const ex = grid._ext || { l: 0, t: 0, r: 0, b: 0 };
      if (c0?.xy) [x, y] = c0.xy;
      else {
        while (e && e !== grid) { x += e.offsetLeft; y += e.offsetTop; e = e.offsetParent; }
        if (e !== grid) { const kr = k.getBoundingClientRect(), gr = grid.getBoundingClientRect(); x = kr.left - gr.left; y = kr.top - gr.top; }
        x += ex.l; y += ex.t;   // 배경은 여백까지 늘린 판 기준
      }
      // _lqdx: 넘기는 동안 버튼판은 옆으로 움직이고 배경은 제자리 → 배경을 반대로 그만큼 밂 (bindSwipe의 background-position과 같음)
      // 배경 위치·크기(bgFit): 꽉 채운 크기 × z, 남는 부분 중 x·y% 자리 (CSS background-position %와 같은 뜻)
      const ft = grid._fit || { z: 1, x: 50, y: 50 };
      const gw = c0?.gw ?? grid.clientWidth + ex.l + ex.r, gh = c0?.gh ?? grid.clientHeight + ex.t + ex.b, s = Math.max(gw / bt.w, gh / bt.h) * ft.z, dw = bt.w * s, dh = bt.h * s, dx = (gw - dw) * ft.x / 100 - (grid._lqdx || 0), dy = (gh - dh) * ft.y / 100;
      gl.uniform4f(U.bgM, 1 / (dpr * dw), 1 / (dpr * dh), (x - dx) / dw, (y - dy) / dh);
      const ldx = grid._lqdx || 0;   // 넘기는 중엔 배경 판이 제자리라 그만큼 반대로
      gl.uniform4f(U.bgClip, (-x - ldx) * dpr, -y * dpr, (gw - x - ldx) * dpr, (gh - y) * dpr);
      gl.uniform1f(U.bgo, grid._bgo ?? 1);
      if (!c0) k._lqc = { W, H, ks, xy: [x, y], gw, gh };
      // 흐림: 화면 px → 배경 그림 px 로 바꿔 같은 크기만큼 흐린 배경을 씀
      const blr = num('--lqbl', 0);
      if (blr > 0 && !bt.anim) { const r = Math.max(1, Math.round(blr * bt.w / dw)); const bb = lqBlurTex(src, im, bt, r); if (bb) bt = bb; }
    }
  }
  if (!c0 && !bt) k._lqc = { W, H, ks };
  // 아이콘을 올릴 때 배경 텍스처 바인딩을 덮어쓰지 않도록 두 입력은 마지막에 함께 지정한다.
  gl.uniform1f(U.hasBg, bt ? 1 : 0);
  // 버튼 속 그림 (꽉 채우기 + 확대·옮기기, CSS와 같은 계산)
  // 움직이는 그림(GIF 등)은 WebGL에 첫 장면만 들어가서 셰이더에 넣지 않고 원래 img 한 장으로 보여 줌
  let it = null;
  if (photo) {
    const src = img.currentSrc || img.src;
    it = lqTex(src, img);
    if (!it && !img._lqWait) { img._lqWait = true; img.addEventListener('load', () => lqKey(k), { once: true }); }
    if (it) {
      const iz = parseFloat(ks.getPropertyValue('--iz')) || 1, ixn = parseFloat(ks.getPropertyValue('--ixn')) || 0, iyn = parseFloat(ks.getPropertyValue('--iyn')) || 0;
      const c = Math.max(W / it.w, H / it.h), iw = it.w * c, ih = it.h * c;
      const left = (W - iw) / 2 + ixn * W / 100 / iz, top = (H - ih) / 2 + iyn * W / 100 / iz;
      gl.uniform4f(U.imM, 1 / (dpr * iz * iw), 1 / (dpr * iz * ih), (W / 2 - W / (2 * iz) - left) / iw, (H / 2 - H / (2 * iz) - top) / ih);
      gl.uniform1f(U.io, num('--io', 1));
      gl.uniform2f(U.texel, 1 / it.w, 1 / it.h);
      gl.uniform1f(U.detail, fast || bt?.anim ? 0 : Math.min(.44, Math.max(0, c * iz * dpr - 1) * .48));
    }
  }
  // 그림은 셰이더 한 곳에서만 그림 (원래 img는 숨김). 예전엔 가운데만 img로 얹었더니 휜 가장자리와 겹쳐 두 장으로 보였음
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, bt ? bt.t : G.empty);
  gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, it ? it.t : G.empty);
  gl.uniform1f(U.hasImg, it ? 1 : 0); gl.uniform1f(U.hole, 0);
  if (photo && img.complete && !it) return liquidFallback(k);
  gl.clearColor(0, 0, 0, 0); gl.clear(gl.COLOR_BUFFER_BIT);
  gl.drawArrays(gl.TRIANGLES, 0, 3);
  if (cv.width !== w || cv.height !== h) { cv.width = w; cv.height = h; }
  const g = cv.getContext('2d');
  if (!g || gl.isContextLost() || (it && !fast && gl.getError() !== gl.NO_ERROR)) return liquidFallback(k);
  g.clearRect(0, 0, w, h); g.drawImage(G.cv, 0, 0);
  cv.hidden = false;
  k.classList.remove('lqfallback');
  k.classList.toggle('lqimg', !!it);
  if (bt?.anim && cv.isConnected) {
    lqMoving.add(cv);
    if (!lqTimer && !document.hidden) lqTimer = setInterval(lqUpdateMoving, 40);
  } else lqMoving.delete(cv);
}
/// root 안의 리퀴드 버튼을 다시 그림 (버튼판 크기·배경이 바뀌었을 때, 새로 그린 버튼)
function lqPlace(root, fast = false) {
  if (!root) return;
  for (const cv of root.querySelectorAll('canvas.klq')) {
    if (fast) { const r = cv.getBoundingClientRect(); if (r.right < 0 || r.left > innerWidth) continue; }   // 화면 밖 버튼은 건너뜀
    lqKey(cv.parentElement, fast);
  }
}
/// 배경 고정으로 버튼판을 옆으로 밀 때: 버튼판 위치와 리퀴드 버튼 속 배경을 같은 장면에서 함께 바꿈
/// (예전엔 CSS로 움직이고 위치를 따로 읽어 따라 그려서, 아이폰에서 그림이 한 박자 늦어 거꾸로 흐르는 것처럼 보였음)
function slideSet(items, lq) {
  for (const it of items) if (it.el) { it.el.style.transition = 'none'; it.el.style.transform = `translate3d(${it.x}px,0,0)`; if (lq) it.el._lqdx = it.x; }
  if (lq) for (const it of items) if (it.el) lqPlace(it.el, true);
}
const EASE_OUT = p => 1 - Math.pow(1 - p, 3), EASE_BACK = p => { const c = 1.25, q = p - 1; return 1 + (c + 1) * q * q * q + c * q * q; };
/// items: [{el, from, to}] 를 ms 동안 움직임. 멈추는 함수 돌려줌
function slideAnim(items, ms, ease, lq, done) {
  const t0 = performance.now(); let raf = 0;
  const step = now => {
    const p = Math.min(1, (now - t0) / ms), e = ease(p);
    slideSet(items.map(it => ({ el: it.el, x: it.from + (it.to - it.from) * e })), lq);
    if (p < 1) raf = requestAnimationFrame(step); else done?.();
  };
  raf = requestAnimationFrame(step);
  return () => cancelAnimationFrame(raf);
}
/// 버튼판 자리에 배경만 깐 고정 판 (버튼판은 자기 배경을 숨기고 그 위로 움직임). 치우는 함수 돌려줌
function pinBg(grid, bg) {
  const L = document.createElement('div');
  L.className = 'swbg';
  const ex = grid._ext || { l: 0, t: 0, r: 0, b: 0 };   // 늘린 배경 그대로
  L.style.cssText = `left:${grid.offsetLeft - ex.l}px;top:${grid.offsetTop - ex.t}px;width:${grid.offsetWidth + ex.l + ex.r}px;height:${grid.offsetHeight + ex.t + ex.b}px;--bgimg:url("${bg}");--bgo:${grid._bgo ?? 1};--bgsz:${grid.style.getPropertyValue('--bgsz') || 'cover'};--bgx:${grid._fit?.x ?? 50}%;--bgy:${grid._fit?.y ?? 50}%`;
  grid.parentElement.insertBefore(L, grid.parentElement.firstChild);
  grid.classList.add('swfix');
  return () => { L.remove(); grid.classList.remove('swfix'); };
}
// 새로 생긴 리퀴드 버튼은 다음 장면에 그림 (편집 화면 미리보기·넘기기 옆 장 포함)
let lqPending = new Set(), lqRaf = 0;
new MutationObserver(ms => {
  for (const m of ms) for (const n of m.addedNodes) {
    if (n.nodeType !== 1) continue;
    if (n.matches?.('img[data-icon-url]')) watchIcon(n);
    n.querySelectorAll?.('img[data-icon-url]').forEach(watchIcon);
    if (n.matches?.('canvas.klq')) lqPending.add(n.parentElement);
    n.querySelectorAll?.('canvas.klq').forEach(c => lqPending.add(c.parentElement));
  }
  if (lqPending.size && !lqRaf) lqRaf = requestAnimationFrame(() => { lqRaf = 0; const ks = lqPending; lqPending = new Set(); ks.forEach(k => k?.isConnected && lqKey(k)); });
}).observe(document.documentElement, { childList: true, subtree: true });
// 움직이는 그림: 셰이더가 지금 장면으로 다시 그림 (초당 25번, 화면에 보이는 버튼만)
const lqMoving = new Set();
let lqTimer = 0, lqBatch = null;
function lqUpdateMoving() {
  lqBatch = {};
  try { lqDrawVisible(); }
  finally { lqBatch = null; }
  if (!lqMoving.size || document.hidden) { clearInterval(lqTimer); lqTimer = 0; }
}
function lqDrawVisible() {
  for (const cv of lqMoving) {
    if (!cv.isConnected) { lqMoving.delete(cv); continue; }
    if (document.hidden) continue;
    const k = cv.parentElement;
    const r = cv.getBoundingClientRect();
    if (r.bottom < 0 || r.top > innerHeight || r.right < 0 || r.left > innerWidth) continue;
    lqKey(k);
  }
}
document.addEventListener('visibilitychange', () => {
  if (document.hidden) { clearInterval(lqTimer); lqTimer = 0; }
  else if (lqMoving.size && !lqTimer) lqTimer = setInterval(lqUpdateMoving, 40);
});
const reflective = new Set(['metal', 'ice', 'gem', 'gel', 'lens', 'glass', 'glassin', 'acrylic', 'soft', 'bevel', 'frost', 'fluent', 'mica', 'liquid']);
function decorVars(k, L, bgA) {
  const fx = k.fx === 'shine' ? 'soft' : k.fx || '', v = [], bs = [], bsi = [], cls = [];   // 반짝임은 없앰 → 부드러움으로
  // 전체 투명도는 바탕(색·효과·테두리·그림자)에만. 아이콘·글씨는 그대로 또렷하게
  const ko = clampN(k.keyOpacity, 0, 100, 100) / 100;
  const sh = clampN(k.shadow, 0, 100), bl = clampN(k.blur, 0, 40), bw = clampN(k.border, 0, 8);
  const f = n => (+n).toFixed(1);
  if (k.radius !== undefined && k.radius !== '') v.push(`--r:calc(var(--tile, 90px) * ${clampN(k.radius, 0, 50, 9)} / 100)`);
  if (ko < 1) { v.push(`--ko:${ko}`); cls.push('ko'); }
  if (fx) cls.push('fx-' + fx);
  if (reflective.has(fx)) cls.push('reflective');
  // 유리: 왼쪽 위에서 비추는 부드러운 빛 + 아래쪽 그늘 + 가장자리 빛 (줄무늬 없이)
  if (fx === 'glass') {
    v.push('--fxbg:radial-gradient(130% 90% at 15% 0%, rgba(255,255,255,.30), rgba(255,255,255,.06) 45%, rgba(255,255,255,0) 60%), linear-gradient(180deg, rgba(255,255,255,0) 55%, rgba(0,0,0,.14))');
    bsi.push('inset 0 1px 0 rgba(255,255,255,.55)', 'inset 0 0 0 1px rgba(255,255,255,.14)', 'inset 0 -10px 18px -12px rgba(0,0,0,.35)');
  }
  // 흐린 반투명: 윈도우 아크릴 (흐림 + 아주 옅은 입자 + 윗변 빛)
  if (fx === 'frost') {
    v.push('--fxbg:var(--noise), linear-gradient(180deg, rgba(255,255,255,.08), rgba(255,255,255,0) 60%)');
    bsi.push('inset 0 1px 0 rgba(255,255,255,.22)', 'inset 0 0 0 1px rgba(255,255,255,.07)');
  }
  // 입체: 위가 밝고 아래가 어두운 매끈한 곡면 (가운데 끊김 없이) + 윗변 빛 + 아랫변 두께
  if (fx === 'bevel') {
    v.push('--fxbg:linear-gradient(180deg, rgba(255,255,255,.22), rgba(255,255,255,.05) 40%, rgba(0,0,0,.06) 70%, rgba(0,0,0,.24))');
    bsi.push('inset 0 1px 0 rgba(255,255,255,.38)', 'inset 0 -3px 0 rgba(0,0,0,.28)', 'inset 0 0 0 1px rgba(0,0,0,.18)');
  }
  // 부드러움: 말랑하게 볼록 (왼쪽 위 빛, 오른쪽 아래 그늘)
  if (fx === 'soft') {
    v.push('--fxbg:linear-gradient(135deg, rgba(255,255,255,.16), rgba(255,255,255,0) 45%, rgba(0,0,0,0) 55%, rgba(0,0,0,.22))');
    bsi.push('inset 2px 2px 3px rgba(255,255,255,.14)', 'inset -3px -3px 6px rgba(0,0,0,.22)');
  }
  // 금속: 빛 띠가 위아래로 지나가는 매끈한 금속 + 윗변 반사 + 얇은 테
  if (fx === 'metal') {
    v.push('--fxbg:linear-gradient(180deg, #ffffff61, #ffffff0a 19%, #ffffff2e 26%, #0000001f 49%, #00000030 54%, #ffffff21 76%, #ffffff0a 86%, #00000042)');
    bsi.push('inset 0 1px 0 rgba(255,255,255,.75)', 'inset 0 -1px 0 rgba(0,0,0,.5)', 'inset 0 0 0 1px rgba(0,0,0,.4)', 'inset 0 0 0 2px rgba(255,255,255,.12)');
  }
  // 유리 속: 그림 위 유리 반사(비스듬히 끊긴 빛) + 아래 되비침 + 두꺼운 유리 테 + 위아래 안쪽 그늘
  if (fx === 'glassin') {
    v.push('--fxbg:linear-gradient(165deg, rgba(255,255,255,.42) 0%, rgba(255,255,255,.14) 30%, rgba(255,255,255,0) 31%), radial-gradient(70% 30% at 50% 108%, rgba(255,255,255,.22), rgba(255,255,255,0) 70%), linear-gradient(180deg, rgba(0,0,0,.30), rgba(0,0,0,0) 12%, rgba(0,0,0,0) 85%, rgba(0,0,0,.28))');
    bsi.push('inset 0 0 0 1px rgba(255,255,255,.38)', 'inset 0 0 0 4px rgba(255,255,255,.07)');
  }
  // 두꺼운 렌즈: 위쪽 둥근 반사 + 가장자리로 갈수록 어두운 굴절 + 두꺼운 테
  if (fx === 'lens') {
    v.push('--fxbg:radial-gradient(42% 26% at 50% 26%, rgba(255,255,255,.5), rgba(255,255,255,.06) 96%, rgba(255,255,255,0) 100%), radial-gradient(72% 72% at 50% 50%, rgba(255,255,255,0) 70%, rgba(255,255,255,.12)), radial-gradient(75% 75% at 50% 50%, rgba(0,0,0,0) 55%, rgba(0,0,0,.42))');
    bsi.push('inset 0 0 0 1.5px rgba(255,255,255,.45)', 'inset 0 0 0 6px rgba(255,255,255,.06)');
  }
  // 얼음 속: 가장자리는 서리처럼 뿌옇고 가운데는 맑게 + 차가운 테
  if (fx === 'ice') {
    v.push('--fxbg:linear-gradient(150deg, rgba(255,255,255,.28), rgba(255,255,255,0) 35%), radial-gradient(60% 60% at 50% 50%, rgba(225,240,255,0) 55%, rgba(225,240,255,.30) 90%)');
    bsi.push('inset 0 0 0 1px rgba(230,245,255,.55)', 'inset 0 2px 0 rgba(255,255,255,.5)');
  }
  // 젤(물방울): 위쪽 둥근 큰 반사 + 아래에서 빛 받음
  if (fx === 'gel') {
    v.push('--fxbg:radial-gradient(43% 26% at 50% 25%, rgba(255,255,255,.62), rgba(255,255,255,.10) 95%, rgba(255,255,255,0) 100%), radial-gradient(80% 45% at 50% 105%, rgba(255,255,255,.35), rgba(255,255,255,0) 70%)');
    bsi.push('inset 0 0 0 1px rgba(255,255,255,.25)', 'inset 0 -3px 0 rgba(0,0,0,.22)');
  }
  // 아크릴 판: 두꺼운 투명판 (왼쪽 위 밝은 옆면, 오른쪽 아래 어두운 옆면) + 비스듬한 빛 한 줄
  if (fx === 'acrylic') {
    v.push('--fxbg:linear-gradient(125deg, #ffffff29, transparent 23% 34%, #ffffff30 35%, #ffffff08 51%, transparent 52%, #ffffff1c 58%, transparent 59%, #0000001f)');
    bsi.push('inset 0 0 0 1px rgba(255,255,255,.3)', 'inset 3px 3px 0 rgba(255,255,255,.12)', 'inset -3px -3px 0 rgba(0,0,0,.18)');
  }
  // 보석: 모서리 두 곳 반짝 + 윗면 빛 + 밝은 테·어두운 테
  if (fx === 'gem') {
    v.push('--fxbg:radial-gradient(18% 18% at 18% 16%, rgba(255,255,255,.75), rgba(255,255,255,0) 70%), radial-gradient(12% 12% at 84% 82%, rgba(255,255,255,.45), rgba(255,255,255,0) 70%), linear-gradient(160deg, #ffffff47, #ffffff0f 27%, #00000017 27.5%, transparent 49%, #ffffff21 73%, #0000002e 73.5%, #0000000a)');
    bsi.push('inset 0 0 0 1.5px rgba(255,255,255,.5)', 'inset 0 0 0 3px rgba(0,0,0,.25)', 'inset 0 0 22px rgba(255,255,255,.14)');
  }
  // ---- 37번 새 효과 ----
  // 아크릴 (Fluent): 뒤를 많이 흐림(프리셋) + 옅은 어둠 층 + 고운 알갱이 + 윗변 빛
  if (fx === 'fluent') {
    v.push('--fxbg:var(--noise), linear-gradient(180deg, rgba(255,255,255,.07), rgba(255,255,255,0) 50%), linear-gradient(rgba(20,20,26,.18), rgba(20,20,26,.18))');
    bsi.push('inset 0 1px 0 rgba(255,255,255,.30)', 'inset 0 0 0 1px rgba(255,255,255,.08)');
  }
  // 미카 (Fluent): 흐림 없이 배경화면 평균색으로 살짝 물든 불투명 판 (가장 가벼움)
  if (fx === 'mica') {
    const t = pageAvg(), base = isHex(L.color) ? L.color : '#202020';
    v.push(`--cbg:${t ? mixHex(base, t, .35) : base}`);
    bsi.push('inset 0 0 0 1px rgba(255,255,255,.08)', 'inset 0 1px 0 rgba(255,255,255,.06)');
  }
  // 토널 (Material 3): 그림 대표색의 깊은 톤(밝기 24%)으로 칠한 판, 그림자·빛 없음. 누르면 모서리가 둥글어지고 물결
  if (fx === 'tonal') {
    const a = L.image ? imgAvg(L.image) : null;
    if (a) v.push(`--cbg:${tonalHex(a)}`);
  }
  // 앰비언트: 버튼 속 그림 색이 버튼 밖으로 은은하게 번짐 (움직이는 그림이면 빛도 따라 바뀜 → ambientTick)
  if (fx === 'ambient') {
    const a = (L.image ? imgAvg(L.image) : null) || (isHex(L.color) ? L.color : '#5a6cff');
    const c = glowHex(a);
    v.push(`--amb:${c}`, `--ambs:${f(1 + sh * .5)}`);
    cls.push('amb');
  }
  // 네온: 어두운 바탕 + 색 테두리 + 안팎으로 번지는 빛 (빛은 아래에서)
  if (fx === 'neon') v.push('--fxbg:linear-gradient(rgba(8,8,10,.72), rgba(8,8,10,.72))');
  // 리퀴드 글래스: 버튼 모습은 전부 셰이더(canvas.klq)가 그림 (시안과 같게: 흐림·덧칠 없음, 아래로 부드러운 그림자)
  if (bl > 0 && fx !== 'liquid') { v.push(`--bl:${bl}px`); cls.push('blur'); }
  const bc = isHex(k.borderColor) ? k.borderColor : '#ffffff';
  // 그림자: 가까운 진한 것 + 멀리 부드러운 것 두 겹
  if (fx === 'liquid') v.push(`--lqbev:${clampN(k.lqBev, 8, 40, Math.round(LQ_BEV * 100)) / 100}`, `--lqstr:${clampN(k.lqStr, 0, 200, Math.round(LQ_STR * 100)) / 100}`, `--lqlit:${clampN(k.lqLit, 0, 100, Math.round(LQ_LIT * 100)) / 100}`, `--lqbl:${clampN(k.lqBlur, 0, 40, 0)}`);
  if (fx === 'liquid') bs.push('0 calc(var(--tile, 90px) * .05) calc(var(--tile, 90px) * .14) rgba(0,0,0,.38)');   // 시안 그림자
  else if (sh > 0 && fx !== 'glow' && fx !== 'neon') {
    const a = sh / 100 * ko;
    bs.push(`0 ${f(sh * .03)}px ${f(sh * .06)}px rgba(0,0,0,${(a * .5).toFixed(2)})`, `0 ${f(sh * .12)}px ${f(sh * .32)}px rgba(0,0,0,${(a * .45).toFixed(2)})`);
  }
  // 빛남 / 네온: 가까운 빛 + 먼 은은한 빛 + 안쪽 빛
  const gc = isHex(k.borderColor) ? k.borderColor : isHex(L.color) ? L.color : '#ffffff';
  if (fx === 'glow') {
    bs.push(`0 0 0 1px ${hexA(gc, .8 * ko)}`, `0 0 ${f(3 + sh * .09)}px ${hexA(gc, .65 * ko)}`, `0 0 ${f(10 + sh * .26)}px ${hexA(gc, .35 * ko)}`);
    bsi.push('inset 0 1px 0 rgba(255,255,255,.3)', `inset 0 0 ${f(6 + sh * .1)}px ${hexA(gc, .4)}`);
  }
  if (fx === 'neon') {
    bs.push(`0 0 ${f(3 + sh * .06)}px ${hexA(gc, .9 * ko)}`, `0 0 ${f(10 + sh * .3)}px ${hexA(gc, .5 * ko)}`);
    bsi.push(`inset 0 0 ${f(6 + sh * .1)}px ${hexA(gc, .55)}`);
  }
  // 테두리: 유리·흐림은 빛 받는 쪽이 밝은 그라데이션 테두리, 나머지는 한 색
  if (fx === 'neon') { cls.push('edge'); v.push(`--bw:${Math.max(bw, 2)}px`, `--edge:linear-gradient(${gc}, ${gc})`); }
  else if (bw > 0) {
    cls.push('edge');
    v.push(`--bw:${bw}px`);
    v.push(`--edge:${fx === 'glass' || fx === 'frost'
      ? `linear-gradient(160deg, ${hexA(bc, .65)}, ${hexA(bc, .14)} 42%, ${hexA(bc, .05)} 62%, ${hexA(bc, .32)})`
      : `linear-gradient(${bc}, ${bc})`}`);
  }
  if (bs.length || bsi.length) v.push(`--bs:${[...bs, ...bsi].join(', ')}`);
  if (bs.length) v.push(`--bso:${bs.join(', ')}`);
  if (bsi.length) v.push(`--bsi:${bsi.join(', ')}`);
  // 그림으로 꽉 찬 버튼: 빛 효과(반사·안쪽 빛)는 그림 위 층(.kup)에 그림. 네온의 어두운 바탕은 그림을 가리므로 아래에 둠
  const fxb = v.find(x => x.startsWith('--fxbg:'));
  if (fxb && fx !== 'neon') v.push('--fxt:' + fxb.slice(7));
  return { vars: v.length ? ';' + v.join(';') : '', cls: cls.join(' ') };
}
const FX_LIST = [['', '없음'], ['liquid', '리퀴드'], ['fluent', '아크릴'], ['mica', '미카'], ['reveal', '리빌'], ['tonal', '토널'], ['ambient', '앰비언트'],
  ['glass', '유리'], ['frost', '흐린 반투명'], ['bevel', '입체'], ['soft', '부드러움'], ['metal', '금속'], ['glow', '빛남'], ['neon', '네온'],
  ['glassin', '유리 속'], ['lens', '렌즈'], ['ice', '얼음'], ['gel', '젤'], ['acrylic', '아크릴 판'], ['gem', '보석']];
const FX_PRESET = {
  '': { fx: undefined, bgOpacity: undefined, blur: undefined, shadow: undefined, border: undefined, borderColor: undefined },
  glass: { fx: 'glass', bgOpacity: 35, blur: 14, border: undefined, borderColor: undefined, shadow: 25 },
  frost: { fx: 'frost', bgOpacity: 55, blur: 20, border: undefined, shadow: 15 },
  bevel: { fx: 'bevel', bgOpacity: undefined, shadow: 40, blur: undefined, border: undefined },
  soft: { fx: 'soft', bgOpacity: undefined, shadow: 30, blur: undefined, border: undefined },
  metal: { fx: 'metal', bgOpacity: undefined, shadow: 35, blur: undefined, border: undefined },
  glow: { fx: 'glow', bgOpacity: undefined, shadow: 55, blur: undefined },
  neon: { fx: 'neon', bgOpacity: undefined, shadow: 50, blur: undefined, border: 2 },
  liquid: { fx: 'liquid', bgOpacity: 12, blur: 2, shadow: 30, border: undefined, borderColor: undefined },
  glassin: { fx: 'glassin', bgOpacity: undefined, blur: undefined, shadow: 40, border: undefined },
  lens: { fx: 'lens', bgOpacity: undefined, blur: undefined, shadow: 45, border: undefined },
  ice: { fx: 'ice', bgOpacity: undefined, blur: undefined, shadow: 35, border: undefined },
  gel: { fx: 'gel', bgOpacity: undefined, blur: undefined, shadow: 40, border: undefined },
  acrylic: { fx: 'acrylic', bgOpacity: undefined, blur: undefined, shadow: 45, border: undefined },
  gem: { fx: 'gem', bgOpacity: undefined, blur: undefined, shadow: 40, border: undefined },
  fluent: { fx: 'fluent', bgOpacity: 45, blur: 28, shadow: 20, border: undefined, borderColor: undefined },
  mica: { fx: 'mica', bgOpacity: undefined, blur: undefined, shadow: 15, border: undefined, borderColor: undefined },
  reveal: { fx: 'reveal', bgOpacity: undefined, blur: undefined, shadow: undefined, border: undefined, borderColor: undefined },
  tonal: { fx: 'tonal', bgOpacity: undefined, blur: undefined, shadow: undefined, border: undefined, borderColor: undefined },
  ambient: { fx: 'ambient', bgOpacity: undefined, blur: undefined, shadow: 50, border: undefined, borderColor: undefined },
};
// ---- 효과용 색 도우미 ----
const hexRgb = h => { const n = parseInt(h.slice(1), 16); return [n >> 16, (n >> 8) & 255, n & 255]; };
const rgbHex = (r, g, b) => '#' + [r, g, b].map(x => Math.round(Math.max(0, Math.min(255, x))).toString(16).padStart(2, '0')).join('');
const mixHex = (a, b, t) => { const x = hexRgb(a), y = hexRgb(b); return rgbHex(...x.map((v, i) => v + (y[i] - v) * t)); };
/// 그림의 평균색 (불러오는 중이면 null, 다 불러오면 다시 그려짐)
function imgAvg(url) {
  const px = sampleImage(url);
  if (!px) return null;
  if (px.avg) return px.avg;
  let r = 0, g = 0, b = 0, n = 0;
  for (let i = 0; i < px.data.length; i += 16) { const a = px.data[i + 3] / 255; r += px.data[i] * a; g += px.data[i + 1] * a; b += px.data[i + 2] * a; n += a; }
  return px.avg = n > 0 ? rgbHex(r / n, g / n, b / n) : '#404040';
}
const pageAvg = () => { const u = pageBg(); return u ? imgAvg(u) : null; };
/// 버튼판 전체가 같은 효과 값 (색·아이콘·이름·그라데이션은 버튼마다)
const DECOR_F = ['fx', 'keyOpacity', 'blur', 'radius', 'shadow', 'border', 'borderColor', 'bgOpacity', 'lqBev', 'lqStr', 'lqLit', 'lqBlur'];

/// 크기·위치(imageZoom·X·Y)는 이미지와 아이콘이 같은 칸을 씀. 이미지를 뺀 버튼(imageFit만 남음)은 그 값이 옛 이미지 것이라 아이콘엔 안 씀
const picAdj = (k, hasImg) => hasImg || !k.imageFit ? { z: +k.imageZoom || 100, x: +k.imageX || 0, y: +k.imageY || 0 } : { z: 100, x: 0, y: 0 };
/// 이미지를 처음 넣거나 뺄 때: 크기·위치를 처음으로 (이미지 ↔ 아이콘끼리 값이 넘어가지 않게)
function swapPic(k, url) {
  if (!k.image === !url) return;
  delete k.imageZoom; delete k.imageX; delete k.imageY;
  if (!url) delete k.imageFit;
}
const attrs0 = (k, o) => o.preview ? '' : `data-pos="${o.pos}" data-id="${esc(k.id)}" ${o.drag ? 'draggable="true"' : ''}`;
const IMG_PIXELS = new Map();
// 저장된 주소는 유지하고, 전송 실패 때만 새 캐시 키로 다시 받는다.
const iconRetries = new Map();
const iconSrc = url => iconRetries.get(url)?.src || url;
function recoverIcon(img, stalled = false) {
  const url = img.dataset.iconUrl;
  if (!url || !/^\/icons\/[0-9a-f]{32}\.(png|jpg|gif|webp|svg)$/.test(url)) return;
  let rec = iconRetries.get(url);
  if (!rec) iconRetries.set(url, rec = { n: 0, timer: 0 });
  if (rec.timer || rec.n >= 3 || document.hidden) return;
  rec.timer = setTimeout(() => {
    rec.timer = 0;
    if (document.hidden) return;
    const targets = [...document.querySelectorAll('img[data-icon-url]')].filter(el =>
      el.dataset.iconUrl === url && !el.naturalWidth && (el.complete || stalled));
    if (!targets.length) return;
    rec.src = url + '?retry=' + Date.now();
    rec.n++;
    IMG_PIXELS.delete(url);
    for (const el of targets) { el.src = rec.src; watchIcon(el); }
  }, [700, 2200, 6000][rec.n]);
}
// 전송 중 멈추면 브라우저에서 error가 오지 않을 수 있다.
const pendingIcons = new WeakMap();
function watchIcon(img) {
  if (!img.isConnected || pendingIcons.has(img) || img.naturalWidth || document.hidden) return;
  const timer = setTimeout(() => {
    pendingIcons.delete(img);
    if (img.isConnected && !img.naturalWidth) recoverIcon(img, true);
  }, 20000);
  pendingIcons.set(img, timer);
}
function stopWatching(img) {
  clearTimeout(pendingIcons.get(img));
  pendingIcons.delete(img);
}
document.addEventListener('error', e => {
  stopWatching(e.target);
  if (e.target.matches?.('img[data-icon-url]')) recoverIcon(e.target);
}, true);
document.addEventListener('load', e => {
  const img = e.target, url = img.dataset?.iconUrl;
  stopWatching(img);
  if (!url || !img.naturalWidth) return;
  const rec = iconRetries.get(url);
  if (rec && img.getAttribute('src') === rec.src) rec.n = 0;
  if (rec || IMG_PIXELS.get(url) === 'fail') {
    if (IMG_PIXELS.get(url) === 'fail') IMG_PIXELS.delete(url);
    sampleImage(url);
  }
}, true);
function resumeIcons() {
  if (document.hidden) return;
  for (const img of document.querySelectorAll('img[data-icon-url]')) {
    if (!img.complete) { watchIcon(img); continue; }
    if (img.naturalWidth) continue;
    const rec = iconRetries.get(img.dataset.iconUrl);
    if (rec) rec.n = 0;
    recoverIcon(img);
  }
}
window.addEventListener('online', resumeIcons);
document.addEventListener('visibilitychange', resumeIcons);
let imgRedrawT = 0;
function sampleImage(url) {
  if (!url) return null;
  const hit = IMG_PIXELS.get(url);
  if (hit) return hit === 'loading' || hit === 'fail' ? null : hit;
  IMG_PIXELS.set(url, 'loading');
  const im = new Image();
  im.onload = () => {
    try {
      const w = im.naturalWidth, h = im.naturalHeight;
      const sw = Math.min(w, 64), sh = Math.min(h, 64);
      const c = document.createElement('canvas'); c.width = sw; c.height = sh;
      const g = c.getContext('2d'); g.drawImage(im, 0, 0, sw, sh);
      IMG_PIXELS.set(url, { w: sw, h: sh, nw: w, nh: h, data: g.getImageData(0, 0, sw, sh).data });
      // 다 읽으면 다시 그림 (넘기는 중이면 끝날 때까지 미룸 → 예전엔 그냥 건너뛰어 글자 자동 색이 안 바뀐 채로 남았음)
      clearTimeout(imgRedrawT);
      const redraw = () => { if (S.swiping || dragging || S.carrying) { imgRedrawT = setTimeout(redraw, 300); return; } renderGrid(); refreshPreview(); };
      imgRedrawT = setTimeout(redraw, 30);
    } catch (e) { IMG_PIXELS.set(url, 'fail'); clientLog('그림 색 읽기 실패 ' + url + ' ' + (e?.name || '') + ' ' + (e?.message || '')); }
  };
  im.onerror = () => { IMG_PIXELS.set(url, 'fail'); clientLog('그림 불러오기 실패 ' + url); };
  im.src = iconSrc(url);
  return null;
}
function sampleAt(px, u, v) {
  const x = Math.max(0, Math.min(px.w - 1, Math.floor(u * px.w)));
  const y = Math.max(0, Math.min(px.h - 1, Math.floor(v * px.h)));
  const i = (y * px.w + x) * 4;
  return [px.data[i], px.data[i + 1], px.data[i + 2], px.data[i + 3] / 255];
}
/// reg: [u0,u1,v0,v1] 버튼 안 글씨 칸 자리 (0~1). 없으면 이름표 자리
function backdrop(k, L, clear, bgA, mo, o = {}, reg = null) {
  const bgUrl = o.preview ? '' : pageBg();
  const bgPx = bgUrl && mo('bg') > 0 ? sampleImage(bgUrl) : null;
  const imgPx = L.image && mo('image') > 0 ? sampleImage(L.image) : null;
  const cover = k.imageFit === 'cover' && L.image;
  const lp = k.labelPos || 'below';
  const statAll = k.action?.type === 'stat' && STAT_PANELS.includes(k.action.show || 'all');
  let u0 = 0.15, u1 = 0.85, v0 = 0.64, v1 = 0.92;
  if (statAll) { v0 = 0.15; v1 = 0.85; }
  else if (cover || lp !== 'below') {
    if (lp === 'top') { v0 = 0.06; v1 = 0.34; }
    else if (lp === 'middle') { v0 = 0.34; v1 = 0.66; }
    else if (lp === 'free') {
      const lx = Math.max(0, Math.min(1, (+k.labelX || 50) / 100)), ly = Math.max(0, Math.min(1, (+k.labelY || 50) / 100));
      u0 = Math.max(0, lx - 0.25); u1 = Math.min(1, lx + 0.25);
      v0 = Math.max(0, ly - 0.14); v1 = Math.min(1, ly + 0.14);
    }
  } else { v0 = 0.79; v1 = 0.95; }
  if (reg) [u0, u1, v0, v1] = reg;

  const d = dev();
  const fit = o.preview ? { z: 1, x: 50, y: 50 } : pageFit();
  const cols = d?.cols || 5, rows = d?.rows || 3;
  const pos = o.pos ?? -1;
  const col = pos >= 0 ? pos % cols : 0, row = pos >= 0 ? Math.floor(pos / cols) : 0;
  let br = 38, bg = 38, bb = 38, ba = 0;
  if (!clear && /^#[0-9a-f]{6}$/i.test(L.color || '')) {
    const n = parseInt(L.color.slice(1), 16);
    br = n >> 16; bg = (n >> 8) & 255; bb = n & 255;
    ba = bgA * mo('key');
  }
  const ko = mo('key'), bgo = mo('bg'), imo = mo('image');
  const iz = Math.max(0.2, (+k.imageZoom || 100) / 100), ix = (+k.imageX || 0) / 100, iy = (+k.imageY || 0) / 100;
  let sum = 0, sum2 = 0, sr = 0, sg = 0, sb = 0, cnt = 0;
  const blend = (c, sr, sg, sb, sa) => { if (sa <= 0) return; c[0] = sr * sa + c[0] * (1 - sa); c[1] = sg * sa + c[1] * (1 - sa); c[2] = sb * sa + c[2] * (1 - sa); };
  for (let yi = 0; yi < 3; yi++) {
    const v = v0 + (v1 - v0) * (yi + 0.5) / 3;
    for (let xi = 0; xi < 5; xi++) {
      const u = u0 + (u1 - u0) * (xi + 0.5) / 5;
      const c = [20, 20, 20];
      if (bgPx && pos >= 0) {
        // 배경 위치·크기 반영, 보기 화면은 여백까지 늘린 판 기준 (칸 단위)
        const e = o.preview || S.edit ? { l: 0, t: 0, r: 0, b: 0 } : S.bgExt || { l: 0, t: 0, r: 0, b: 0 };
        const W = cols + e.l + e.r, H = rows + e.t + e.b;
        const sc = Math.max(W / bgPx.nw, H / bgPx.nh) * fit.z;
        const fw = bgPx.nw * sc, fh = bgPx.nh * sc;
        const bu = (col + u + e.l - (W - fw) * fit.x / 100) / fw, bv = (row + v + e.t - (H - fh) * fit.y / 100) / fh;
        if (bu >= 0 && bu <= 1 && bv >= 0 && bv <= 1) {
          const s = sampleAt(bgPx, bu, bv);
          blend(c, s[0], s[1], s[2], s[3] * bgo);
        }
      }
      if (ba > 0) blend(c, br, bg, bb, ba);
      if (k.fx === 'neon') blend(c, 8, 8, 10, 0.72 * ko);
      if (imgPx && (cover || lp !== 'below')) {
        if (cover) {
          const z = Math.max(1, iz), rw = Math.max(1, imgPx.nw / imgPx.nh), rh = Math.max(1, imgPx.nh / imgPx.nw);
          const wf = 1 / (rw * z), hf = 1 / (rh * z);
          const cx = Math.max(wf / 2, Math.min(1 - wf / 2, 0.5 - ix / (rw * z)));
          const cy = Math.max(hf / 2, Math.min(1 - hf / 2, 0.5 - iy / (rh * z)));
          const s = sampleAt(imgPx, cx - wf / 2 + u * wf, cy - hf / 2 + v * hf);
          blend(c, s[0], s[1], s[2], s[3] * imo);
        } else {
          const box = 0.68;
          const bx = (u - 0.5) / box - ix, by = (v - 0.5) / box - iy;
          const lx = bx / iz + 0.5, ly = by / iz + 0.5;
          const rk = Math.min(1 / imgPx.nw, 1 / imgPx.nh);
          const dw = imgPx.nw * rk, dh = imgPx.nh * rk;
          const iu = (lx - (1 - dw) / 2) / dw, iv = (ly - (1 - dh) / 2) / dh;
          if (iu >= 0 && iu <= 1 && iv >= 0 && iv <= 1) {
            const s = sampleAt(imgPx, iu, iv);
            blend(c, s[0], s[1], s[2], s[3] * imo);
          }
        }
      }
      const y = (0.299 * c[0] + 0.587 * c[1] + 0.114 * c[2]) / 255;
      sum += y; sum2 += y * y; sr += c[0]; sg += c[1]; sb += c[2];
      cnt++;
    }
  }
  if (!cnt) return { r: 20, g: 20, b: 20, lum: 0.08, sd: 0 };
  const m = sum / cnt;
  return { r: sr / cnt, g: sg / cnt, b: sb / cnt, lum: m, sd: Math.sqrt(Math.max(0, sum2 / cnt - m * m)) };
}
/// 글자 '자동' 색 (PC 버튼판 Icons.AutoText와 같은 계산)
/// 후보: 뒤 색조의 아주 밝은·진한 색, 보색의 밝은·진한 색, 흰·검 → 뒤 대표색과 대비가 가장 큰 것 (색 있는 후보를 조금 우대)
/// sh: 옅은 반대 밝기 그림자 (뒤가 얼룩덜룩할수록 진하게)
const relLum = (r, g, b) => { const f = v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); }; return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b); };
const contrast = (a, b) => (Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05);
function autoText(s) {
  const [h, sat] = rgb2hsl(s.r / 255, s.g / 255, s.b / 255);
  const lb = relLum(s.r, s.g, s.b), hc = (h + 0.5) % 1, cs = Math.min(0.7, Math.max(0.35, sat));
  // 대비 7(충분히 잘 보임)까지만 비교 → 다 넘으면 색 있는 후보가 이김
  const cand = [[hsl2hex(h, Math.min(sat, 0.5) * 0.9, 0.93), 1.03], [hsl2hex(h, Math.min(sat, 0.5) * 0.9, 0.12), 1.03],
    [hsl2hex(hc, cs, 0.86), 1], [hsl2hex(hc, cs, 0.18), 1], ['#ffffff', 0.96], ['#111111', 0.96]];
  let best = null, bs = -1;
  for (const [c, w] of cand) { const sc = Math.min(contrast(relLum(...hexRgb(c)), lb), 7) * w; if (sc > bs) { bs = sc; best = c; } }
  const light = relLum(...hexRgb(best)) > 0.4, busy = Math.min(1, s.sd / 0.2);
  const sh = (light ? hsl2hex(h, Math.min(sat, 0.4), 0.06) : hsl2hex(h, Math.min(sat, 0.3), 0.96)) + Math.round((0.4 + 0.35 * busy) * 255).toString(16).padStart(2, '0');
  return { fg: best, sh };
}
function rgb2hsl(r, g, b) {
  const mx = Math.max(r, g, b), mn = Math.min(r, g, b), l = (mx + mn) / 2;
  if (mx - mn < 1e-6) return [0, 0, l];
  const d = mx - mn, s = l > 0.5 ? d / (2 - mx - mn) : d / (mx + mn);
  let h = mx === r ? (g - b) / d + (g < b ? 6 : 0) : mx === g ? (b - r) / d + 2 : (r - g) / d + 4;
  return [h / 6, s, l];
}
/// 토널 판 색: 같은 색조, 채도 55% 아래, 밝기 24% (어두운 버튼판에서 그림이 바래 보이지 않게). PC Icons.Tonal과 같은 계산
/// 앰비언트 빛 색: 같은 색조, 채도 50% 이상(무채색은 그대로), 밝기 62%. PC Icons.Glow와 같은 계산
const glowHex = hex => { const [h, s] = rgb2hsl(...hexRgb(hex).map(v => v / 255)); return hsl2hex(h, s < .05 ? s : Math.max(s, .5), .62); };
const tonalHex = hex => { const [h, s] = rgb2hsl(...hexRgb(hex).map(v => v / 255)); return hsl2hex(h, Math.min(s, .55), .24); };
function hsl2hex(h, s, l) {
  const q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
  const f = t => { if (t < 0) t += 1; if (t > 1) t -= 1; return t < 1 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2 / 3 ? p + (q - p) * (2 / 3 - t) * 6 : p; };
  return '#' + [f(h + 1 / 3), f(h), f(h - 1 / 3)].map(v => Math.round(Math.max(0, Math.min(1, v)) * 255).toString(16).padStart(2, '0')).join('');
}
// 아이폰 '톡': 버튼 위에 거의 안 보이는 스위치를 겹쳐 손가락이 직접 누르게 (코드로 누르면 안 울림)
// 스위치를 누른 click은 버튼까지 올라가서 원래 동작도 그대로. 누르기 · 길게 · 끌기는 pointer 이벤트라 영향 없음
const HAP_IN = '<input class="hapin" type="checkbox" switch tabindex="-1" aria-hidden="true">';
const hapIn = () => isIPhone && hapticOn() ? HAP_IN : '';
const withHap = h => { const x = hapIn(); return x ? h.replace(/<\/button>\s*$/, x + '</button>') : h; };
// ---------- 버튼 배치 규격 (PC Labels와 같음, 자리는 style.css) ----------
const iconBox = {};
/// 버튼 아이콘을 같은 크기 · 한가운데로: 긴 변이 18이 되게 (0.9~1.25배), 선 굵기는 그대로
function keySvg(name) {
  if (!ICONS[name]) return '';
  if (!iconBox[name]) {
    const t = document.createElement('div');
    t.style.cssText = 'position:fixed;left:-99px;visibility:hidden'; t.innerHTML = svg(name);
    document.body.append(t);
    const b = t.querySelector('path').getBBox(); t.remove();
    const k = Math.min(1.25, Math.max(.9, 18 / Math.max(1, b.width, b.height))), w = 24 / k, r = v => +v.toFixed(3);
    iconBox[name] = { vb: [b.x + b.width / 2 - w / 2, b.y + b.height / 2 - w / 2, w, w].map(r).join(' '), sw: r(1.8 / k) };
  }
  const n = iconBox[name];
  return `<svg class="i" viewBox="${n.vb}" stroke-width="${n.sw}"><path d="${ICONS[name]}"/></svg>`;
}
/// 이름 한 줄: 끝의 (2) · 80% 같은 값은 잘려도 남게 따로
const lblHTML = t => String(t ?? '').split('\n').map(l => { const m = /^(.*\S)(\s+[(\d-]\S*)$/.exec(l); return `<span class="ln"><span class="lt">${esc(m ? m[1] : l)}</span>${m ? `<span class="tl">${esc(m[2])}</span>` : ''}</span>`; }).join('');
let lblCtx; const lblW = new Map();
/// 이름이 길면 조금(80%까지) 줄임. 더 길면 CSS가 … 으로 자름
function lblFit(t, scale = 1) {
  const G = S.cfg.settings;
  const font = `${G.fontBold ? 700 : 500} 100px ${G.font ? `"${G.font.replace(/"/g, '')}", ` : ''}${getComputedStyle(document.documentElement).getPropertyValue('--uifont') || 'sans-serif'}`;
  const key = font + '|' + t;
  let w = lblW.get(key);
  if (w === undefined) {
    lblCtx ??= document.createElement('canvas').getContext('2d'); lblCtx.font = font;
    w = Math.max(...String(t).split('\n').map(l => lblCtx.measureText(l).width)) / 100;
    if (lblW.size > 800) lblW.clear();
    lblW.set(key, w);
  }
  return Math.max(.8, Math.min(1, .87 / (.125 * scale * Math.max(.1, w)))).toFixed(3);
}
const lblScale = k => (k?.action?.type === 'pageIndicator' ? (+k.labelSize || 100) / 100 : 1) * (+S.cfg.settings.fontSize || 100) / 100;
function setLbl(el, k) { const t = look(k).label; el.innerHTML = lblHTML(t); el.style.setProperty('--lf', lblFit(t, lblScale(k))); }
function keyHTML(k, o = {}) { return withHap(keyHTML0(k, o)); }
function keyHTML0(k, o = {}) {
  const L = look(k, o.forceOn);
  const G = S.cfg.settings;
  // 화면 설정의 아이콘·폰트·그림·버튼 불투명도 (이 기기의 모든 버튼에 곱함)
  const M = dev()?.op || {}, over = !!(k.over && L.image), mo = n => clampN(M[n] ?? 100, 0, 100, 100) / 100 * (over && n === 'image' ? .42 : 1);   // over: 꺼진 방송 = 흐린 그림 위에 달
  const showLabel = G.showLabels !== false && !k.hideLabel && L.label;
  const clear = !L.color;
  const bgA = Math.max(0, Math.min(100, k.bgOpacity ?? 100)) / 100;
  const at = autoText(backdrop(k, L, clear, bgA, mo, o)), fg = at.fg;
  const cover = k.imageFit === 'cover' && L.image;
  const lp = k.labelPos && k.labelPos !== 'below' ? k.labelPos : '';
  const pa = picAdj(k, L.image);
  const ico = L.image ? `<img data-icon-url="${esc(L.image)}" src="${esc(iconSrc(L.image))}" alt="" draggable="false">` : keySvg(L.icon);
  const off = !o.preview && S.state.off?.[k.id];
  const cls = ['key', showLabel ? '' : 'nolabel', L.image ? 'img' : '', cover ? 'cover' : '', showLabel && (lp || cover) ? 'lp-' + (lp || 'bottom') : '',
    clear ? 'clear' : '', o.sel ? 'selk' : '', isSlider(k) ? 'slider' : '', off ? 'off' : '', G.fontBold ? 'b' : '',
    showLabel && !cover && !(lp && L.image) ? 'std' : '', lp === 'free' && k.labelY >= 70 ? 'lowlbl' : '',   // std = 배치 규격대로
    k._pinned ? 'pinned' : ''].join(' ');
  const D = decorVars({ ...k, keyOpacity: 100 * mo('key') }, L, bgA);   // 버튼 투명도는 버튼판 설정 하나로
  const cA = L.color && bgA < 1 && /^#[0-9a-f]{6}$/i.test(L.color) ? `rgba(${parseInt(L.color.slice(1, 3), 16)},${parseInt(L.color.slice(3, 5), 16)},${parseInt(L.color.slice(5, 7), 16)},${bgA})` : L.color;
  const lc = k.labelColor || G.fontColor || fg;
  // 글자 '자동': 글씨 칸마다 그 뒤 배경으로 색을 따로 정함 (이름표·제품명·상태 이름·값)
  const autoOn = !k.labelColor && !G.fontColor;
  const tol = autoOn ? `--tsh:${at.sh};` : '';
  const cellCol = reg => { const a = autoText(backdrop(k, L, clear, bgA, mo, o, reg)); return ` style="color:${a.fg};--tsh:${a.sh}"`; };
  const vars = `--c:${esc(cA || 'transparent')};--fg:${fg};--ic:${esc(k.iconColor || fg)};--lc:${esc(lc)};${tol}` +
    `--is:1;--ls:${lblScale(k)};--io:${mo('image')};--icop:${mo('icon')};--top:${mo('text')};` +
    `--iz:${pa.z / 100};--ix:${pa.x}%;--iy:${pa.y}%;--ixn:${pa.x};--iyn:${pa.y}` +
    (lp === 'free' ? `;--lx:${k.labelX ?? 50}%;--ly:${k.labelY ?? 50}%` : '') + D.vars;
  // 모든 모니터를 같이 바꾸는 밝기·명암 버튼은 이름 앞에 '전체' (모니터별 버튼과 헷갈리지 않게)
  if (isSlider(k) && ['brightness', 'contrast'].includes(k.action.target) && (!k.action.monitor || k.action.monitor === 'all') && L.label && !String(L.label).startsWith('전체')) L.label = '전체 ' + L.label;
  // 맨 위 작은 글씨: 밝기 · 명암은 모니터 이름, 컴퓨터 볼륨 · 마이크 볼륨은 지금 쓰는 장치 이름
  const mon = k.action?.type === 'stat' && ['output', 'input'].includes(k.action.show) ? (k.action.show === 'output' ? '출력 장치' : '입력 장치')
    : isSlider(k) && ['', 'output'].includes(k.action.target || '') ? devNow('out')
    : isSlider(k) && k.action.target === 'mic' ? devNow('in')
    : isSlider(k) && ['brightness', 'contrast'].includes(k.action.target) && k.action.monitor && k.action.monitor !== 'all' ? S.state.monNames?.[k.action.monitor] || '' : '';
  const meter = meterOf(k);
  // 게이지 색: 그 자리 배경에서 잘 보이는 색 (글자 자동 색과 같은 계산)
  const gcol = (isSlider(k) || meter > 0) ? autoText(backdrop(k, L, clear, bgA, mo, o, [0.05, 0.95, 0.3, 0.95])).fg : '';
  // 슬라이더 게이지: 남은 위쪽을 어둡게 (0%면 전부 어둡고 100%면 그대로). 그림이 있든 없든 같은 모습
  const lv0 = isSlider(k) ? levelOf(k.action) : -1;
  const fill = isSlider(k) ? (lv0 >= 0 ? `<span class="fill shade" style="height:${100 - Math.min(100, lv0)}%"></span>` : '')
    : meter > 0 ? `<span class="fill ${k.action.type === 'timer' ? (S.state.timer?.[k.id]?.done ? 'tdone' : 'tfill') : meter >= 90 ? 'hot' : ''}" style="height:${meter}%${k.action.type !== 'timer' && meter < 90 ? `;background:${gcol}4d` : ''}"></span>` : '';
  // 시계 · 달력: 아이콘 · 이름 대신 큰 숫자 (clockTick이 초마다 글자만 바꿈)
  if (isClock(k)) {
    const a = k.action, cc = autoOn ? cellCol : () => '';
    if (a.type === 'calendar' && a.show === 'month') {
      const d = new Date(), first = new Date(d.getFullYear(), d.getMonth(), 1), lead = (first.getDay() - (a.mon ? 1 : 0) + 7) % 7, days = new Date(d.getFullYear(), d.getMonth() + 1, 0).getDate();
      const cellsH = Array.from({ length: lead }, () => '<i></i>').join('') + Array.from({ length: days }, (_, i) => `<i${i + 1 === d.getDate() ? ' class="today"' : ''}>${i + 1}</i>`).join('');
      return `<button class="${cls} ${D.cls} clockk calm" ${attrs0(k, o)} data-cal="${d.toDateString()}" style="${vars}">${D.cls.includes('ko') ? '<span class="kbg"></span>' : ''}<span class="cal"><b${cc([0.1, 0.9, 0.03, 0.18])}>${d.getMonth() + 1}월</b><span class="calg"${cc([0.06, 0.94, 0.2, 0.95])}>${cellsH}</span></span><span class="ring"></span></button>`;
    }
    const { main, sub } = clockText(a), cal = a.type === 'calendar';
    const sz = main.length <= 2 ? 0.56 : main.length <= 5 ? 0.3 : 0.21;
    const subH = sub ? `<small data-ck="sub"${cc(cal ? [0.1, 0.9, 0.1, 0.3] : [0.1, 0.9, 0.66, 0.86])}>${esc(sub)}</small>` : '';
    return `<button class="${cls} ${D.cls} clockk ${cal ? 'calk' : ''}" ${attrs0(k, o)} data-clk="${esc(JSON.stringify(a))}" ${cal ? `data-cal="${new Date().toDateString()}"` : ''} style="${vars}">${D.cls.includes('ko') ? '<span class="kbg"></span>' : ''}<span class="clk">${cal ? subH : ''}<b data-ck="main" style="font-size:calc(var(--tile, 90px) * ${sz})"${cc([0.05, 0.95, 0.25, 0.7])}>${esc(main)}</b>${cal ? '' : subH}</span><span class="ring"></span></button>`;
  }
  const statAll = k.action?.type === 'stat' && STAT_PANELS.includes(k.action.show || 'all');
  if (statAll) {
    const rows = statRows(k.action.show || 'all'), ttl = statTitle(k.action.show);
    // 칸 자리 (CSS 배치와 대략 같게): 제목은 맨 위, 줄은 남은 높이를 나눠 가짐, 이름은 왼쪽 · 값은 오른쪽
    const top = ttl ? 0.2 : 0.1, rh = (0.9 - top) / Math.max(1, rows.length);
    const cc = autoOn ? cellCol : () => '';
    return `<button class="${cls} ${D.cls} statk ${rows.length <= 3 ? 'rows3' : ''}" ${attrs0(k, o)} style="${vars}">${D.cls.includes('ko') ? '<span class="kbg"></span>' : ''}${fill}<span class="stats">${ttl ? `<em${cc([0.06, 0.94, 0.06, 0.18])}>${esc(ttl)}</em>` : ''}${rows.map(([n, v], i) => `<i${cc([0.06, 0.38, top + rh * i, top + rh * (i + 1)])}>${n}</i><b${cc([0.4, 0.94, top + rh * i, top + rh * (i + 1)])}>${esc(v)}</b>`).join('')}</span>${D.cls.includes('edge') ? '<span class="kfx"></span>' : ''}<span class="ring"></span></button>`;
  }
  const source = k.state?.source;
  const muteState = ['outputMuted','micMuted','siteMuted','mvMuted','mvAllMuted'].includes(source);
  const a0 = k.action || {};
  const muted = muteState ? L.on : !o.preview && (!source || source === 'none') && (
    (a0.type === 'mic' || (isSlider(k) && a0.target === 'mic')) && S.state.micMuted ||
    ((isSlider(k) && (!a0.target || a0.target === 'output')) ||
      (a0.type === 'volume' && ['mute','muteOn','muteOff'].includes(a0.mode))) && S.state.outMuted);
  const current = o.preview ? o.devicePreview : S.state.cur?.[k.id];
  const rim = muted ? hex6(k.state?.color, '#9b2c2c') : source === 'mvFocus' && L.on && L.image ? '#3fae78' : current ? hex6(k.deviceRingColor, '#4da3ff') : '';
  const run = (!o.preview && S.state.run?.[k.id] ? '<span class="run"></span>' : '') +
    (rim ? `<span class="curk" style="--device-ring:${rim}"></span>` : '');
  const attrs = attrs0(k, o);
  // 리퀴드: 가장자리가 버튼 주변 배경(.klq)과 안 그림(.ico)을 바깥쪽에서 끌어와 휘어 보여 줌 (lqPlace가 필터를 붙임) + 빛을 따라가는 반사
  const fxn = k.fx || '';
  const lq = fxn === 'liquid' ? '<canvas class="klq"></canvas>' : '';
  const spec = fxn === 'reveal' ? '<span class="kspec"></span>' : reflective.has(fxn) ? '<span class="reflection"></span>' : '';
  return `<button class="${cls} ${D.cls}${mon ? ' hasmon' : ''}" ${attrs} style="${vars}">${D.cls.includes('ko') ? '<span class="kbg"></span>' : ''}${lq}${fill}${ico ? `<span class="ico">${ico}</span>` : ''}${over ? `<span class="ico over">${keySvg(L.icon)}</span>` : ''}${cover ? '<span class="kup"></span>' : ''}${spec}${showLabel ? `<span class="lbl" style="--lf:${lblFit(L.label, lblScale(k))}">${lblHTML(L.label)}</span>` : ''}${run}${mon ? `<span class="mname"${autoOn ? cellCol([0.08, 0.92, 0.02, 0.16]) : ''}>${esc(mon)}</span>` : ''}${D.cls.includes('edge') ? '<span class="kfx"></span>' : ''}<span class="ring"></span></button>`;
}
function navKeyHTML(kind) { return withHap(navKeyHTML0(kind)); }
function navKeyHTML0(kind) {
  const showLabel = S.cfg.settings.showLabels !== false;
  if (kind === 'back') return `<button class="key back ${showLabel ? 'std' : 'nolabel'}" data-pos="-1" data-nav="back" style="--fg:#f0f0f0"><span class="ico">${keySvg('arrow-left')}</span>${showLabel ? '<span class="lbl">뒤로</span>' : ''}</button>`;
  const prev = kind === 'prev', dim = prev ? S.sub <= 0 : S.sub >= S.subPages - 1;
  return `<button class="key nav ${dim ? 'navdim' : ''} ${showLabel ? 'std' : 'nolabel'}" data-nav="${kind}" style="--fg:${dim ? '#4a4a4a' : '#f0f0f0'}"><span class="ico">${keySvg(prev ? 'arrow-left' : 'arrow-right')}</span>${showLabel ? `<span class="lbl">${prev ? '이전' : `다음 ${S.sub + 1}/${S.subPages}`}</span>` : ''}</button>`;
}

// ---------------- 화면 ----------------
function render() {
  if (!S.cfg) return;
  localStorage.setItem('deck.dev', S.devId);
  if (S.setView && !useTabbar()) S.setView = false;   // 넓어지면 설정 탭 화면은 닫음
  S.tabbed = useTabbar();
  document.body.classList.toggle('tabbed', S.tabbed);
  document.body.classList.toggle('edit', S.edit && !S.setView);
  if (!S.edit || S.setView) document.body.classList.remove('preview');
  document.body.classList.toggle('ed-narrow', S.edit && !S.setView && narrow());
  document.documentElement.style.setProperty('--kfont', S.cfg.settings.font ? `"${S.cfg.settings.font.replace(/"/g, '')}", var(--uifont)` : 'var(--uifont)');
  document.title = S.editorMode ? 'MyDeck 편집' : 'MyDeck';
  $('.ctx')?.remove();
  if (S.setView) renderSetPage(); else if (S.edit) renderEditor(); else renderViewer();
  if (S.tabbed && !$('#app > .tabbar')) { $('#app').insertAdjacentHTML('beforeend', tabbarHTML()); bindTabbar(); }
  setOnline(S.online);
  if (!S.edit || S.setView) watchDeckSize();
}
/// 버튼판 자리 크기가 바뀌면(아래 탭이 붙거나, 오프라인 줄, 화면 높이 등) 칸 크기 다시 맞춤.
/// 전에는 아래 탭을 붙이기 전에 칸 크기를 재서, 폰에서 버튼이 탭 높이만큼 커져 위아래가 잘렸음
let deckRO;
function watchDeckSize() {
  deckRO?.disconnect();
  const area = $('.deck') || $('.ed .canvas');
  if (!area || !window.ResizeObserver) return;
  deckRO = new ResizeObserver(() => { const g = $('.grid', area); if (g && area.isConnected) sizeGrid(g, area); });
  deckRO.observe(area);
}
/// 아이폰 홈 화면 앱: 화면 높이가 상태 표시줄만큼 짧게 잡혀 아래가 비는 경우가 있음 → 실제 화면 높이로 채움
function fitAppHeight() {
  const ios = /iPhone|iPad|iPod/.test(navigator.userAgent) || (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  let h = innerHeight;
  if (STANDALONE && ios) h = Math.max(h, matchMedia('(orientation: portrait)').matches ? Math.max(screen.width, screen.height) : Math.min(screen.width, screen.height));
  document.documentElement.style.setProperty('--apph', h + 'px');
}
fitAppHeight();
addEventListener('resize', fitAppHeight);
addEventListener('orientationchange', () => setTimeout(fitAppHeight, 300));

/// 버튼판 보기 (폰·아이패드)
function renderViewer() {
  const p = prof(), chain = folderChain();
  $('#app').innerHTML = `
    <div class="top">
      <button class="chip strong" data-act="profiles" title="프로필">${esc(p?.name || '프로필')}${profsOf(S.devId).length > 1 ? svg('arrow-down') : ''}</button>
      ${chain.length ? `<span class="crumb">› ${esc(chain.map(k => k.label || '폴더').join(' › '))}</span>` : ''}
      <div class="pager"></div>
      <span class="acts"></span>
    </div>
    <div class="offline" hidden>PC 연결 끊김 · 다시 연결 중…</div>
    <div class="deck"><div class="grid"></div></div>`;
  $('.pager').addEventListener('click', e => {
    const b = e.target.closest('[data-go]');
    if (!b) return;
    const i = +b.dataset.go, cur = S.subPages > 1 ? S.sub : S.page;
    if (i !== cur) flipTo(i);
  });
  $('[data-act=profiles]').onclick = profileMenu;
  drawTopActs();
  renderGrid();
  bindViewer($('.grid'));
  bindSwipe($('.deck'));
}

function profileMenu(e) {
  const list = profsOf(S.devId);
  if (list.length < 2) return;
  ctxMenu(e, list.map(p => [p.name + (p.id === S.profId ? '  ✓' : ''), async () => {
    try { await api('/api/profile', { device: S.devId, profile: p.id }); S.profId = p.id; S.page = 0; S.folders = []; render(); } catch (err) { toast(err.message, true); }
  }]));
}

/// 칸 크기: 화면에 맞추되 기기 배열(칸×줄)은 그대로
function sizeGrid(grid, area) {
  const d = dev(), cols = d.cols, rows = d.rows;
  // 폰 편집 화면은 아래로 스크롤되니까 너비에만 맞춤
  // 폰·아이패드 편집 화면은 전체가 스크롤: 아래 설정 칸 윗부분이 보이게 버튼판 높이를 줄임
  const edH = S.edit ? (S.studioLayout === 'stacked' ? area.clientHeight : $('.ed')?.clientHeight || 0) : 0;
  const compact = S.edit && narrow();
  const W = area.clientWidth - (S.edit && !compact ? 28 : 24);
  const controls = S.edit ? ($('.crumbs', area)?.offsetHeight || 0) + ($('.pagebar', area)?.offsetHeight || 0) + 34 : 24;
  const H = (S.edit ? edH : area.clientHeight) - controls - (compact ? 70 : S.bgAdj ? 18 : 0);
  const gapR = 4 / 76;
  let t = Math.floor(Math.min(W / (cols + (cols-1)*gapR), (H > 120 ? H : 9999) / (rows + (rows-1)*gapR)));
  if (S.edit) t = Math.min(t, compact ? 112 : 176);
  t = Math.max(S.edit ? 24 : 40, t);
  if (S.edit) t = Math.min(t, Math.max(12, Math.floor((W - (cols-1)*Math.max(2, Math.round(t*gapR))) / cols)));
  grid.style.setProperty('--cols', cols);
  let th = t;
  const gap = Math.max(2, Math.round(t * gapR));
  if (!S.edit && innerWidth < 700) {
    // 폰: 화면에 들어가는 가장 큰 정사각형 버튼
    const cs = getComputedStyle(area);
    const w = area.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight);
    const h = area.clientHeight - parseFloat(cs.paddingTop) - parseFloat(cs.paddingBottom);
    const tw = Math.floor((w - (cols - 1) * gap) / cols), thh = Math.floor((h - (rows - 1) * gap) / rows);
    if (tw > 30 && thh > 30) { t = Math.min(tw, thh); th = t; }
  }   // 아이패드·PC 화면도 늘 정사각형
  grid.style.setProperty('--tile', t + 'px');
  grid.style.setProperty('--tileH', th + 'px');
  grid.style.setProperty('--gap', gap + 'px');
  // 버튼은 그대로, 배경만 버튼판 바깥 여백(화면 끝)까지 늘림 (보기 화면만)
  const ex = { l: 0, t: 0, r: 0, b: 0 };
  if (!S.edit) {
    ex.l = Math.max(0, grid.offsetLeft); ex.t = Math.max(0, grid.offsetTop);
    ex.r = Math.max(0, area.clientWidth - ex.l - grid.offsetWidth); ex.b = Math.max(0, area.clientHeight - ex.t - grid.offsetHeight);
  }
  grid._ext = ex; grid.classList.toggle('bgext', !S.edit);
  for (const [n, v] of Object.entries(ex)) grid.style.setProperty('--ex' + n, v + 'px');
  const ux = cols / (grid.offsetWidth || 1), uy = rows / (grid.offsetHeight || 1);   // 글자 자동 색용 (칸 단위)
  S.bgExt = { l: ex.l * ux, t: ex.t * uy, r: ex.r * ux, b: ex.b * uy };   // 다음 그리기부터 씀 (여기서 다시 그리면 크기가 왔다 갔다 하며 끝없이 다시 그렸음)
  if (grid._fit?.z > 1 || !S.edit) bgSize(grid);
  lqPlace(grid);
}

let dragging = false;
function gridHTML(list) {
  return list.map(c => {
    if (c.kind === 'back' || c.kind === 'prev' || c.kind === 'next') return navKeyHTML(c.kind);
    if (c.kind === 'key') return keyHTML(c.key, { pos: c.pos, sel: S.edit && S.sel === c.pos, drag: false });
    const hidden = !S.edit && (dev().kind !== 'virtual' || dev().vsd?.hideEmpty);
    const cls = `key slot ${hidden ? 'hidden' : ''} ${S.edit && S.sel === c.pos ? 'selk' : ''}`;
    return S.edit ? `<button class="${cls}" data-pos="${c.pos}" aria-label="${c.pos + 1}번 빈 칸에 동작 추가"></button>` : `<div class="${cls}" data-pos="${c.pos}"></div>`;
  }).join('');
}
/// 배경: 프로필이 '하나로'(bgMode one)면 모든 장·폴더가 같은 배경(넘겨도 가만히), 아니면 페이지마다
const bgOne = (p = prof()) => p?.bgMode === 'one';
const pageBg = () => S.pinned ? '' : bgOne() ? prof()?.background || '' : !inFolder() ? prof()?.pages[S.page]?.background : '';
/// 배경 위치·크기가 저장된 곳 (배경이 있는 곳과 같음: 하나로면 프로필, 아니면 그 페이지)
const bgHolder = (p = prof(), i = S.page) => S.pinned ? null : bgOne(p) ? p : !inFolder() ? p?.pages[i] : null;
/// 배경 위치·크기: z = 꽉 채운 크기의 배수(1~3), x·y = 남는 부분 중 어디를 보일지(0~100, 50이 가운데). 버튼판 크기와 상관없음
const bgFit = o => ({ z: clampN(o?.bgZoom, 100, 300, 100) / 100, x: clampN(o?.bgX, 0, 100, 50), y: clampN(o?.bgY, 0, 100, 50) });
const pageFit = () => bgFit(bgHolder());
const fitKey = f => f ? `${f.z}|${f.x}|${f.y}` : '';
// 배경 그림은 ::before 에 그려서 불투명도(버튼판 설정 '배경')를 따로 줌
function paintBg(grid, bg, fit = pageFit()) {
  const bgo = clampN(dev()?.op?.bg ?? 100, 0, 100, 100) / 100;
  grid._bg = bg || ''; grid._bgo = bgo; grid._fit = fit;
  grid.classList.toggle('bgimg', !!bg);
  grid.style.setProperty('--bgimg', bg ? `url("${bg}")` : 'none');
  grid.style.setProperty('--bgo', bgo);
  grid.style.setProperty('--bgx', fit.x + '%'); grid.style.setProperty('--bgy', fit.y + '%');
  bgSize(grid);
}
/// 키운 배경의 크기(px): 꽉 채운 크기 × z. 원래 크기(1배)면 그냥 cover (그림 크기를 몰라도 됨)
function bgSize(el, w = el.clientWidth + (el._ext?.l || 0) + (el._ext?.r || 0), h = el.clientHeight + (el._ext?.t || 0) + (el._ext?.b || 0)) {
  const f = el._fit, src = (el._bg || '').replace(/^url\(["']?|["']?\)$/g, '');
  if (!src || !f || f.z === 1 || !w || !h) { el.style.setProperty('--bgsz', 'cover'); return; }
  const im = lqBgImg(src);
  if (!im.naturalWidth) { el.style.setProperty('--bgsz', 'cover'); im.addEventListener('load', () => bgSize(el), { once: true }); return; }
  const s = Math.max(w / im.naturalWidth, h / im.naturalHeight) * f.z;
  el.style.setProperty('--bgsz', `${im.naturalWidth * s}px ${im.naturalHeight * s}px`);
}
/// soft: 상태(볼륨·켜짐 등)만 바뀌었을 때. 바뀐 버튼만 갈아 끼움
/// (매번 전부 새로 그리면 GIF가 처음부터 다시 돌고, 흐림 효과를 폰이 전부 다시 계산해서 무거움)
// PC 편집기가 유휴 상태이면 반복되는 GIF 미리보기만 정지한다.
// 원본 img와 저장된 위치·확대율은 그대로 둬서 입력 즉시 재생한다.
(() => {
  if (!new URLSearchParams(location.search).has('editor')) return;
  let sleeping = false, timer = 0, last = 0;
  const frozen = new Map();
  const freeze = img => {
    if (!sleeping || !S.edit || !img.isConnected || !img.complete || !img.naturalWidth ||
        !/\.gif(?:[?#]|$)/i.test(img.currentSrc || img.src) || frozen.has(img) ||
        !img.matches('.ed .grid .key:not(.selk) .ico img, .ed .fxsq .ico img')) return;
    const r = img.getBoundingClientRect();
    if (!r.width || !r.height) return;
    const c = document.createElement('canvas');
    const ratio = Math.min(1, 1024 / Math.max(img.naturalWidth, img.naturalHeight),
      devicePixelRatio * Math.max(r.width / img.naturalWidth, r.height / img.naturalHeight));
    c.width = Math.max(1, Math.round(img.naturalWidth * ratio));
    c.height = Math.max(1, Math.round(img.naturalHeight * ratio));
    c.className = 'idle-still';
    const ctx = c.getContext('2d');
    if (!ctx) return;
    try { ctx.drawImage(img, 0, 0, c.width, c.height); } catch { return; }
    img.after(c);
    img.classList.add('idle-source');
    frozen.set(img, c);
  };
  function rest() {
    if (performance.now() - last < 6000) {
      timer = setTimeout(rest, 6000 - (performance.now() - last) + 1); return;
    }
    timer = 0; sleeping = true;
    document.querySelectorAll('.ed .ico img').forEach(freeze);
  }
  function wake() {
    last = performance.now();
    if (sleeping) {
      sleeping = false;
      for (const [img, c] of frozen) { img.classList.remove('idle-source'); c.remove(); }
      frozen.clear();
    }
    if (!timer) timer = setTimeout(rest, 6000);
  }
  document.addEventListener('load', e => {
    if (!sleeping || e.target.tagName !== 'IMG') return;
    for (const [img] of frozen) if (!img.isConnected) frozen.delete(img);
    freeze(e.target);
  }, true);
  for (const name of ['pointermove','pointerdown','keydown','wheel','focus'])
    window.addEventListener(name, wake, { capture: true, passive: true });
  wake();
})();

function renderGrid({ soft = false } = {}) {
  if (soft && (S.carrying || $('.grid .key.picked'))) return;   // 버튼을 들고 있는 동안 갈아 끼우면 비켜 준 버튼이 제자리로 돌아가 겹침 (놓으면 다시 그림)
  const grid = $('.grid');
  if (!grid || !S.cfg) return;
  const bg = pageBg(), bgo = clampN(dev()?.op?.bg ?? 100, 0, 100, 100) / 100;
  const html = gridHTML(cells());
  if (soft && grid._h != null) {
    if (grid._bg !== (bg || '') || grid._bgo !== bgo || fitKey(grid._fit) !== fitKey(pageFit())) { paintBg(grid, bg); lqPlace(grid); }   // 배경이 바뀌면 리퀴드 버튼 속 배경도
    if (html === grid._h && grid.children.length === grid._parts?.length) return;
    const tpl = document.createElement('template'); tpl.innerHTML = html;
    const nk = [...tpl.content.children], parts = nk.map(n => n.outerHTML), ok = [...grid.children];
    if (grid._parts?.length === nk.length && ok.length === nk.length) {
      nk.forEach((n, i) => { if (parts[i] !== grid._parts[i]) ok[i].replaceWith(n); });
      grid._h = html; grid._parts = parts;
      // 바뀐 버튼만 새로 그림 (새 canvas는 지켜보기가 다음 장면에 그림). 예전엔 값 하나 바뀔 때마다 리퀴드 버튼 전부를 다시 그려 폰에서 1초마다 끊겼음
      return;
    }
  }
  grid.innerHTML = html;
  grid._h = html; grid._parts = [...grid.children].map(n => n.outerHTML);
  grid.classList.toggle('arrange', !!S.arrange && !S.edit);
  paintBg(grid, pageBg());
  if (S.edit) { renderPageBar(); renderCrumbs(); markEmptyHint(grid); } else renderPager();
  sizeGrid(grid, grid.parentElement);
  bgAdjDraw(grid);
}

/// 편집 화면: 배경 위치·크기 조절 (버튼 그림 조절과 같은 방식: 끌어서 옮기기, 모서리 끌어 키우기, 크기 슬라이더)
function bgAdjDraw(grid) {
  document.querySelector('.bgadj')?.remove();
  if (!S.bgAdj) return;
  if (!S.edit || !grid._bg || !grid.isConnected) { S.bgAdj = false; return; }
  const box = grid.offsetParent || grid.parentElement;
  const o = document.createElement('div');
  o.className = 'bgadj';
  o.innerHTML = `<div class="bga-img"></div><i class="bga-h" data-c="tl"></i><i class="bga-h" data-c="tr"></i><i class="bga-h" data-c="bl"></i><i class="bga-h" data-c="br"></i>
    <div class="bga-bar"><span class="lab">배경 크기 <b class="bga-v"></b></span><input type="range" min="100" max="300" step="5" class="bga-z">
      <button class="btn bga-reset">처음대로</button><button class="btn primary bga-done">완료</button></div>`;
  box.appendChild(o);
  // 조절 테두리 안의 손가락·마우스는 넘기기·버튼 옮기기로 가지 않게
  for (const ev of ['touchstart', 'touchmove', 'mousedown']) o.addEventListener(ev, e => e.stopPropagation(), { passive: true });
  let fit = { ...grid._fit };
  const place = () => {
    o.style.cssText = `left:${grid.offsetLeft}px;top:${grid.offsetTop}px;width:${grid.offsetWidth}px;height:${grid.offsetHeight}px`;
    const im = lqBgImg(grid._bg.replace(/^url\(["']?|["']?\)$/g, ''));
    const W = grid.clientWidth, H = grid.clientHeight, fr = $('.bga-img', o);
    if (im.naturalWidth) {
      const s = Math.max(W / im.naturalWidth, H / im.naturalHeight) * fit.z, dw = im.naturalWidth * s, dh = im.naturalHeight * s;
      fr.style.cssText = `left:${(W - dw) * fit.x / 100}px;top:${(H - dh) * fit.y / 100}px;width:${dw}px;height:${dh}px`;
    } else im.addEventListener('load', place, { once: true });
    $('.bga-z', o).value = Math.round(fit.z * 100); $('.bga-v', o).textContent = Math.round(fit.z * 100) + '%';
  };
  // 보기만 바꿈 (끄는 동안 매번 저장하지 않음)
  let raf = 0;
  const show = () => {
    grid._fit = fit; grid.style.setProperty('--bgx', fit.x + '%'); grid.style.setProperty('--bgy', fit.y + '%'); bgSize(grid); place();
    if (!raf) raf = requestAnimationFrame(() => { raf = 0; lqPlace(grid); });
  };
  const save = () => edit(cfg => {
    const h = bgHolder(prof(cfg));
    if (!h) return;
    if (fit.z === 1) delete h.bgZoom; else h.bgZoom = Math.round(fit.z * 100);
    if (fit.x === 50) delete h.bgX; else h.bgX = Math.round(fit.x * 10) / 10;
    if (fit.y === 50) delete h.bgY; else h.bgY = Math.round(fit.y * 10) / 10;
  }, { inspector: false });
  place();
  // 끌어서 옮기기: 그림이 손가락을 따라감 (남는 부분 안에서만)
  o.addEventListener('pointerdown', e => {
    if (e.target.closest('.bga-bar')) return;
    e.preventDefault();
    const im = lqBgImg(grid._bg.replace(/^url\(["']?|["']?\)$/g, ''));
    if (!im.naturalWidth) return;
    const W = grid.clientWidth, H = grid.clientHeight, x0 = e.clientX, y0 = e.clientY, f0 = { ...fit };
    const corner = e.target.dataset.c;
    const r = grid.getBoundingClientRect(), cx = r.left + r.width / 2, cy = r.top + r.height / 2, d0 = Math.hypot(x0 - cx, y0 - cy) || 1;
    try { o.setPointerCapture(e.pointerId); } catch { }
    const move = ev => {
      if (corner) fit = { ...fit, z: Math.min(3, Math.max(1, f0.z * Math.hypot(ev.clientX - cx, ev.clientY - cy) / d0)) };
      else {
        const s = Math.max(W / im.naturalWidth, H / im.naturalHeight) * fit.z, ow = W - im.naturalWidth * s, oh = H - im.naturalHeight * s;
        const nx = ow < -0.5 ? ((ow * f0.x / 100) + ev.clientX - x0) / ow * 100 : 50, ny = oh < -0.5 ? ((oh * f0.y / 100) + ev.clientY - y0) / oh * 100 : 50;
        fit = { ...fit, x: Math.min(100, Math.max(0, nx)), y: Math.min(100, Math.max(0, ny)) };
      }
      show();
    };
    const up = () => { o.removeEventListener('pointermove', move); o.removeEventListener('pointerup', up); o.removeEventListener('pointercancel', up); save(); };
    o.addEventListener('pointermove', move); o.addEventListener('pointerup', up); o.addEventListener('pointercancel', up);
  });
  // 휠로 크기
  o.addEventListener('wheel', e => { if (e.target.closest('.bga-bar')) return; e.preventDefault(); fit = { ...fit, z: Math.min(3, Math.max(1, fit.z * (e.deltaY < 0 ? 1.05 : 1 / 1.05))) }; show(); clearTimeout(o._wt); o._wt = setTimeout(save, 300); }, { passive: false });
  $('.bga-z', o).addEventListener('input', e => { fit = { ...fit, z: +e.target.value / 100 }; show(); });
  $('.bga-z', o).addEventListener('change', save);
  $('.bga-reset', o).onclick = () => { fit = { z: 1, x: 50, y: 50 }; show(); save(); };
  $('.bga-done', o).onclick = () => { S.bgAdj = false; o.remove(); sizeGrid(grid, grid.parentElement); };
}
/// 편집 화면에서 페이지가 비어 있으면: 첫 칸이 깜빡이고 동작 목록이 그쪽으로 살짝 밀림 (끌어다 놓으라는 뜻, 글 대신)
function markEmptyHint(grid) {
  const empty = !grid.querySelector('.key[data-id]');
  if (empty) grid.querySelector('.key.slot')?.classList.add('hintslot');
  $('.ed .lib')?.classList.toggle('hint', empty && !narrow());
}
// 동작 목록에서 끄는 동안: 놓을 수 있는 빈 칸이 숨 쉬듯 빛남
document.addEventListener('dragstart', e => { if (e.target.closest?.('[data-lib],[data-dw]')) document.body.classList.add('libdragging'); });
for (const ev of ['dragend', 'drop']) document.addEventListener(ev, () => document.body.classList.remove('libdragging'));

/// 버튼판 아래 페이지 표시: 점(누르면 그 페이지로) + 지금/전체. 폴더가 여러 장이면 그 장 수
function renderPager() {
  const box = $('.pager');
  if (!box) return;
  const sub = S.subPages > 1;
  const total = sub ? S.subPages : inFolder() ? 1 : (prof()?.pages.length || 1);
  const cur = sub ? S.sub : S.page;
  box.hidden = total < 2;
  if (total < 2) { box.innerHTML = ''; return; }
  box.innerHTML = `<div class="dots ${total > 6 ? 'dense' : ''}">${Array.from({ length: total }, (_, i) =>
    `<button class="${i === cur ? 'on' : ''}" data-go="${i}" aria-label="${i + 1}페이지"><i></i></button>`).join('')}</div>
    <span class="pgnum">${cur + 1} / ${total}</span>`;
}
addEventListener('resize', () => {
  if (!S.cfg) return;
  if (S.tabbed !== useTabbar()) return render();
  if (S.edit && !S.setView && (S.edNarrow !== narrow() || S.studioLayout !== studioLayout())) return render();
  const g = $('.grid'); if (g) sizeGrid(g, g.parentElement);
});

// ---------------- 누르기 (보기 화면) ----------------
let quietBusy = false;
function quietPress(k) {
  if (quietBusy) return;
  quietBusy = true;
  api('/api/press', { key: k.id, how: 'press', device: S.devId, folder: inFolder() ? S.folders.at(-1) : '' }).catch(() => { }).finally(() => { quietBusy = false; });
}
let lvTimer = null, lvPending = null;
function sendLevel(a, value) {
  lvPending = { target: a.target || 'output', value, monitor: a.monitor || 'all', site: a.site || 'all', slot: a.slot || 0 };
  if (lvTimer) return;
  const flush = async () => {
    const p = lvPending; lvPending = null;
    if (!p) { lvTimer = null; return; }
    try { await api('/api/volume', p); } catch (_) { }
    lvTimer = setTimeout(flush, 50);
  };
  lvTimer = setTimeout(flush, 0);
}
/// 방송 버튼을 끄는 동안만 볼륨 버튼처럼: 게이지와 %, 떼면 잠깐 뒤 원래 이름으로
function dragLook(el) {
  clearTimeout(el._dragT);
  if (el._dragEnd) return;
  const l = $('.lbl', el), old = l?.innerHTML, f = document.createElement('span');
  f.className = 'fill shade';
  const top = $$('.ico', el).pop();   // 꽉 찬 그림 위로
  if (top) top.after(f); else el.prepend(f);
  el._dragEnd = () => { el._dragT = setTimeout(() => { f.remove(); if (l) l.innerHTML = old; el._dragEnd = null; }, 800); };
}
function setLocalLevel(k, v, el) {
  const a = lvAct(k), t = a.target || 'output';
  if (t === 'brightness' || t === 'contrast') { const m = S.state.mon || {}; for (const key of (a.monitor && a.monitor !== 'all' ? [a.monitor] : Object.keys(m))) if (m[key]) m[key][t === 'contrast' ? 'c' : 'b'] = v; }
  else if (t === 'mic') S.state.micVol = v;
  else if (t === 'site') { const s = S.state.site || {}; for (const n of (a.site && a.site !== 'all' ? [a.site] : Object.keys(s))) if (s[n]) s[n].vol = v; }
  else if (t === 'mvTile') { const tl = S.state.mv?.tiles?.find(x => x.slot === +a.slot); if (tl) tl.vol = v; }
  else S.state.vol = v;
  lvLocal.set(lvKey(a), { v, until: Date.now() + 6000 });
  const f = $('.fill', el); if (f) f.style.height = (100 - Math.min(100, Math.max(0, v))) + '%';
  const l = $('.lbl', el); if (l) { if (isSlider(k)) setLbl(l, k); else l.textContent = v + '%'; }
  // 같은 대상을 보여 주는 다른 버튼도 (전체 밝기 ↔ 모니터별 등)
  for (const o of $$('.deck > .grid .key.slider[data-id]')) if (o !== el) { const ok = keyAt(+o.dataset.pos); if (ok && isSlider(ok)) { const ov = levelOf(ok.action); const of = $('.fill', o); if (of) of.style.height = (100 - Math.min(100, Math.max(0, ov))) + '%'; const ol = $('.lbl', o); if (ol) setLbl(ol, ok); } }
  sendLevel(a, v);
}

// 스크롤한 포인터에서 뒤늦게 오는 click만 차단한다. 다음 누름은 별도로 판단한다.
let pressGesture = null;
(() => {
  const capture = { capture: true, passive: true };
  const lastScroll = new WeakMap();
  // 누른 곳을 담은 스크롤 칸들의 위치: 뗄 때 달라졌으면 스크롤한 것 (이벤트가 안 오거나 늦게 와도 앎)
  const tops = t => {
    const r = [];
    for (let n = t; n instanceof Element; n = n.parentElement)
      if (n.scrollHeight > n.clientHeight + 1 || n.scrollWidth > n.clientWidth + 1) r.push([n, n.scrollTop, n.scrollLeft]);
    return r;
  };
  addEventListener('pointerdown', e => {
    if (!e.isPrimary || e.button !== 0) return;
    const touch = e.pointerType !== 'mouse';
    const draggingScroll = touch && e.composedPath().some(node => performance.now() - lastScroll.get(node) < 200);   // 미끄러지는 중에 멈추려고 댄 것
    pressGesture = { id: e.pointerId, target: e.target, x: e.clientX, y: e.clientY, moved: draggingScroll, touch, tops: touch ? tops(e.target) : null };
  }, capture);
  const track = e => {
    const p = pressGesture;
    if (!p || p.id !== e.pointerId || p.ended != null) return;
    if (e.type === 'pointercancel' || Math.hypot(e.clientX - p.x, e.clientY - p.y) >= 8) p.moved = true;
    if (e.type !== 'pointermove') {
      if (p.tops?.some(([n, y, x]) => Math.abs(n.scrollTop - y) > 2 || Math.abs(n.scrollLeft - x) > 2)) p.moved = true;
      p.ended = performance.now();
      p.target = null;
    }
  };
  for (const type of ['pointermove', 'pointerup', 'pointercancel']) addEventListener(type, track, capture);
  // 손가락 움직임은 touch 이벤트로도 봄 (스크롤이 시작되면 pointer 이벤트가 끊김)
  addEventListener('touchmove', e => {
    const p = pressGesture, t = e.touches[0];
    if (p?.touch && t && (p.ended == null || performance.now() - p.ended < 500) && Math.hypot(t.clientX - p.x, t.clientY - p.y) >= 8) p.moved = true;
  }, capture);
  addEventListener('scroll', e => {
    lastScroll.set(e.target, performance.now());
    if (pressGesture?.target && e.target.contains?.(pressGesture.target)) pressGesture.moved = true;
  }, capture);
  addEventListener('wheel', () => {
    if (pressGesture?.target) pressGesture.moved = true;
  }, capture);
  addEventListener('click', e => {
    const p = pressGesture;
    // 아이폰 진동용 스위치가 만든 click은 detail이 0이고 손을 떼기 전에 오기도 함 → 그것도 막음 (스크롤하다 눌리던 것)
    const sw = e.target?.classList?.contains('hapin');
    if (!e.isTrusted || !p?.moved || (!e.detail && !sw) || (p.ended == null ? !sw : performance.now() - p.ended > (p.touch ? 800 : 500))) return;
    e.preventDefault();
    e.stopImmediatePropagation();
  }, true);
})();

let rep = null, suppressUntil = 0;
function stopRepeat() { if (!rep) return; clearTimeout(rep.t); if (rep.fired) suppressUntil = Date.now() + 400; rep = null; dragging = false; }
for (const ev of ['pointerup', 'pointercancel', 'blur']) addEventListener(ev, stopRepeat, true);
document.addEventListener('visibilitychange', stopRepeat);

const keyAt = pos => cells().find(c => c.pos === pos && c.kind === 'key')?.key;
const hasHold = k => !!k.logic?.hold || (k.action?.type === 'program' && k.action.hold && k.action.hold !== 'none') || k.action?.type === 'timer';
const hasDouble = k => !!k.logic?.double;

let cancelPress = () => { };
function bindViewer(grid) {
  let sl = null, holdT = null, held = false, dbl = null, arrT = null, p0 = null;
  cancelPress = () => {
    clearTimeout(holdT); clearTimeout(arrT);
    $$('.key.down').forEach(n => n.classList.remove('down'));
    stopRepeat();
    sl = null;
    suppressUntil = Date.now() + 400;
  };
  grid.addEventListener('pointerdown', e => {
    const nav = e.target.closest('[data-nav]');
    if (nav) {
      if (nav.dataset.nav === 'back') { held = false; clearTimeout(holdT); holdT = setTimeout(() => { held = true; S.folders = []; S.sub = 0; render(); }, 550); }
      return;
    }
    const el = e.target.closest('.key[data-id]');
    if (!el) return;
    const k = keyAt(+el.dataset.pos);
    // 옮기기 모드: 조금 움직이면 들어 올려 끌기, 그냥 누르면 그 자리에 간단 설정 창
    if (S.arrange) {
      if (!movable(k)) return;
      const x0 = e.clientX, y0 = e.clientY;
      const mv = ev => { if (Math.hypot(ev.clientX - x0, ev.clientY - y0) > 6) { stop(); startKeyDrag(el, x0, y0); } };
      const up = () => { stop(); if (!pressGesture?.moved) quickEdit(liveKey(el), +el.dataset.pos); };
      const stop = () => { removeEventListener('pointermove', mv); removeEventListener('pointerup', up); removeEventListener('pointercancel', stop); };
      addEventListener('pointermove', mv); addEventListener('pointerup', up); addEventListener('pointercancel', stop);
      return;
    }
    // 아이폰처럼 꾹 누르면 옮기기 모드 (잠금이 꺼져 있을 때. 길게 누르기·계속 실행 동작이 있는 버튼은 그 동작이 먼저)
    clearTimeout(arrT);
    p0 = { x: e.clientX, y: e.clientY };
    if (movable(k) && !layoutLocked() && !hasHold(k) && !(k.repeat && !NO_REPEAT.includes(k.action?.type))) {
      arrT = setTimeout(() => {
        if (!p0) return;
        const pid = e.pointerId;
        cancelPress(); held = true;
        try { el.releasePointerCapture(pid); } catch { }
        navigator.vibrate?.(15);
        enterArrange();
        startKeyDrag(el, p0.lx ?? p0.x, p0.ly ?? p0.y);
      }, 550);
    }
    if (!k || S.state.off?.[k.id]) return;
    el.classList.add('down');
    held = false;
    if (lvAct(k)) {
      sl = { k, el, x: e.clientX, y: e.clientY, start: Math.max(0, levelOf(lvAct(k))), moved: false, h: el.getBoundingClientRect().height };
      el.setPointerCapture(e.pointerId);
    } else if (hasHold(k)) {
      holdT = setTimeout(() => { held = true; el.classList.remove('down'); doPress(el, k, 'hold'); }, 500);
    } else if (k.repeat && !NO_REPEAT.includes(k.action?.type)) {
      stopRepeat();
      const r = rep = { fired: false, iv: 130 };
      dragging = true;
      const tick = () => { if (rep !== r) return; r.fired = true; quietPress(k); r.iv = Math.max(45, r.iv * 0.8); r.t = setTimeout(tick, r.iv); };
      r.t = setTimeout(tick, 400);
    }
  });
  grid.addEventListener('pointermove', e => {
    // 꾹 누르기 도중 손가락이 움직이면 옮기기 모드 취소 (넘기기·슬라이더)
    if (p0) { p0.lx = e.clientX; p0.ly = e.clientY; if (Math.hypot(e.clientX - p0.x, e.clientY - p0.y) > 8) { clearTimeout(arrT); p0 = null; } }
    if (!sl && pressGesture?.target && pressGesture.moved) {
      clearTimeout(holdT);
      stopRepeat();
      e.target.closest('.key')?.classList.remove('down');
    }
    if (!sl || sl.off) return;
    const dy = sl.y - e.clientY, dx = e.clientX - sl.x;
    if (!sl.moved) {
      // 방향을 먼저 봄: 위아래면 슬라이더 조절, 옆이면 페이지 넘기기에 양보 (넘기기와 같은 8px 기준)
      if (Math.abs(dx) < 8 && Math.abs(dy) < 8) return;
      if (Math.abs(dx) >= Math.abs(dy)) { sl.el.classList.remove('down'); sl.off = true; return; }
      sl.moved = true; dragging = true; S.sliding = true;
      if (!isSlider(sl.k)) { sl.el.classList.remove('down'); dragLook(sl.el); }
    }
    setLocalLevel(sl.k, Math.min(100, Math.max(0, Math.round(sl.start + dy * 100 / (sl.h * 2)))), sl.el);
  });
  const end = () => {
    clearTimeout(holdT); clearTimeout(arrT); p0 = null;
    $$('.key.down').forEach(n => n.classList.remove('down'));
    if (sl) { const s = sl; sl = null; dragging = false; if (s.moved || s.off) suppressUntil = Date.now() + 400; if (s.moved) s.el._dragEnd?.(); }
    S.sliding = false;
  };
  grid.addEventListener('pointerup', end);
  grid.addEventListener('pointercancel', end);
  grid.addEventListener('contextmenu', e => e.preventDefault());
  grid.addEventListener('wheel', e => {
    const el = e.target.closest('.key.slider[data-id]');
    if (!el) return;
    e.preventDefault();
    const k = keyAt(+el.dataset.pos), step = +k.action.step || 2;
    setLocalLevel(k, Math.min(100, Math.max(0, levelOf(k.action) + (e.deltaY < 0 ? step : -step))), el);
  }, { passive: false });
  grid.addEventListener('click', e => {
    if (Date.now() < suppressUntil) return;
    // 옮기기 모드에서는 눌러도 실행 안 함. 빈 곳을 누르면 끝
    if (S.arrange) { if (!e.target.closest('.key[data-id]')) exitArrange(); return; }
    const nav = e.target.closest('[data-nav]');
    if (nav) {
      if (held) return;
      haptic();
      if (nav.dataset.nav === 'back') { S.folders.pop(); S.sub = 0; return render(); }
      return flipSub(nav.dataset.nav === 'next' ? 1 : -1);
    }
    const el = e.target.closest('.key[data-id]');
    if (!el || held) return;
    const k = keyAt(+el.dataset.pos);
    if (!k) return;
    if (S.state.off?.[k.id]) return toast('연결 안 됨', true);
    if (isClock(k) && !hasDouble(k) && !k.logic?.hold) return;   // 시계 · 달력은 보기만
    haptic();
    if (hasDouble(k)) {
      if (dbl && dbl.id === k.id) { clearTimeout(dbl.t); dbl = null; return doPress(el, k, 'double'); }
      dbl = { id: k.id, t: setTimeout(() => { dbl = null; doPress(el, k, 'press'); }, 280) };
      return;
    }
    doPress(el, k, 'press');
  });
}

// ---------------- 꾹 눌러서 옮기기 (아이폰 홈 화면처럼) ----------------
const layoutLocked = () => !!dev()?.layoutLocked;
const movable = k => !!k && !k._pinned && (!k.id?.startsWith('__') || (inFolder() && !!contOf().auto));
function enterArrange() {
  if (S.arrange) return;
  S.arrange = true;
  $('.grid')?.classList.add('arrange');
  drawTopActs();
}
function exitArrange() {
  $('.qpop')?.remove();
  if (!S.arrange) return;
  S.arrange = false;
  $('.grid')?.classList.remove('arrange');
  drawTopActs();
}
function toggleLock() {
  const now = !layoutLocked();
  edit(cfg => { const d = devById(S.devId, cfg); if (d) d.layoutLocked = now; }, { inspector: false });
  if (now) exitArrange();
  drawTopActs();
  toast(now ? '배치 잠금' : '배치 잠금 해제');
}
/// 옮기기 모드에서 버튼을 누르면 그 버튼 옆에 뜨는 작은 설정 창: 이름 · 색 · 그림 · 삭제 · 자세히(편집 화면)
function quickEdit(el, pos) {
  $('.qpop')?.remove();
  const k = keyAt(pos);
  if (!k) return;
  if (k.id?.startsWith('__')) return toast('자동 생성 키');   // 방송 버튼 등: 이름 · 그림을 손으로 못 바꿈
  const m = document.createElement('div');
  m.className = 'qpop';
  m.innerHTML = `<input class="inp" data-q="name" value="${esc(k.label || '')}" placeholder="${esc(keyName(k))}" spellcheck="false">
    <div class="qrow">${colorBox('data-q="color"', hex6(k.color, '#262626'))}
      <button class="btn" data-q="img">${svg('image')}그림</button>
      <button class="tool" data-q="del" title="삭제">${svg('trash')}</button></div>
    <button class="btn primary" data-q="more">자세히</button>`;
  document.body.appendChild(m);
  // 버튼 아래(모자라면 위)에, 화면 밖으로 안 나가게
  const r = el.getBoundingClientRect(), mw = m.offsetWidth, mh = m.offsetHeight;
  const below = r.bottom + 8 + mh < innerHeight - 8;
  m.style.left = Math.max(8, Math.min(r.left + r.width / 2 - mw / 2, innerWidth - mw - 8)) + 'px';
  m.style.top = (below ? r.bottom + 8 : Math.max(8, r.top - 8 - mh)) + 'px';
  m.style.transformOrigin = `${r.left + r.width / 2 - parseFloat(m.style.left)}px ${below ? 0 : mh}px`;
  el.classList.add('qsel');
  const close = () => { m.remove(); el.classList.remove('qsel'); removeEventListener('pointerdown', off, true); };
  const off = ev => { if (!m.contains(ev.target)) close(); };
  setTimeout(() => addEventListener('pointerdown', off, true), 0);
  const ctx = ctxNow();
  const put = fn => edit(cfg => { const kk = contAt(cfg, ctx)?.keys?.[pos]; if (kk) { fn(kk); propagate(cfg, kk, null); } }, { inspector: false });
  const nm = $('[data-q=name]', m);
  nm.onchange = () => put(kk => { const v = nm.value.trim(); if (v) kk.label = v; else delete kk.label; });
  nm.onkeydown = e => { if (e.key === 'Enter') { nm.blur(); close(); } };
  $('[data-q=color]', m).onchange = e => put(kk => kk.color = e.target.value);
  $('[data-q=img]', m).onclick = () => pickFile('image/*', async f => {
    try { const u = (await api('/api/icon', { data: await shrinkImage(f) })).url; put(kk => { swapPic(kk, u); kk.image = u; delete kk.imgAuto; kk.imageOpacity ??= 100; kk.imageFit ??= S.cfg.settings.imageFit || 'cover'; }); }
    catch (err) { toast(err.message, true); }
  });
  $('[data-q=del]', m).onclick = () => { close(); if (isFolderKey(k) && Object.keys(k.keys || {}).length && !confirm('폴더 안 버튼도 같이 삭제하시겠습니까?')) return; edit(cfg => { delete contAt(cfg, ctx)?.keys?.[pos]; }, { inspector: false }); };
  $('[data-q=more]', m).onclick = () => { close(); exitArrange(); S.edit = true; S.profId = prof().id; S.sel = pos; render(); };
}
/// 보기 화면 위 오른쪽 버튼: 평소 = 잠금·편집·설정, 옮기기 중 = 완료
function drawTopActs() {
  const box = $('.top .acts');
  if (!box) return;
  const lk = layoutLocked();
  box.innerHTML = S.arrange
    ? `<span class="dim arrhint">끌어서 이동</span><button class="btn primary" data-act="arrdone">완료</button>`
    : `${connHTML()}<button class="tool ${lk ? 'on' : ''}" data-act="lock" title="${lk ? '배치 잠김: 눌러서 풀기' : '배치 잠그기 (꾹 눌러도 안 옮겨지게)'}">${svg(lk ? 'lock' : 'unlock')}</button>
       ${useTabbar() ? '' : `<button class="tool" data-act="edit" title="편집">${svg('pencil')}편집</button>`}`;
  $('[data-act=arrdone]', box)?.addEventListener('click', exitArrange);
  $('[data-act=lock]', box)?.addEventListener('click', toggleLock);
  $('[data-act=edit]', box)?.addEventListener('click', () => { S.edit = true; S.arrange = false; S.profId = prof().id; S.sel = null; render(); });
}
/// 지금 보고 있는 곳 (페이지·폴더·고정 키)
const ctxNow = () => ({ page: S.page, folders: [...S.folders], pinned: !!S.pinned });
const sameCtx = (a, b) => a.page === b.page && a.pinned === b.pinned && a.folders.join('/') === b.folders.join('/');
/// ctx 위치의 키 묶음 (S를 잠깐 바꿔서 contOf로)
function contAt(cfg, ctx) {
  const sv = [S.page, S.folders, S.pinned];
  S.page = ctx.page; S.folders = ctx.folders; S.pinned = ctx.pinned;
  try { return contOf(cfg); } finally { [S.page, S.folders, S.pinned] = sv; }
}
const rerender = () => { if (S.edit) renderEditor(); else render(); };

/// 버튼 하나를 들어서 손가락(마우스)을 따라 움직이고, 놓은 칸으로 옮기기 (사이 키는 한 칸씩 밀림)
/// 들고 있는 채로: 화면 왼쪽·오른쪽 끝이나 뒤로·이전·다음 칸에 잠깐 대고 있으면 그쪽으로 넘어감. 휠로도 넘김
/// 버튼을 옮겨 놓을 자리: 다른 버튼 한가운데면 맞바꿈, 옆쪽(버튼 사이)이면 끼워 넣고 한 칸씩 밀림. PC DropRule과 같음 (from -1 = 다른 화면에서 옴)
function dropRule(cell, fx, from, has, used, sameRow) {
  const SIDE = .25;
  if (cell === from) return { to: from };
  if (!used(cell)) return { to: cell, empty: true };
  if (fx >= SIDE && fx <= 1 - SIDE) return { to: cell, swap: true };
  const left = fx < SIDE, b = left ? cell : cell + 1, side = left ? cell - 1 : cell + 1;   // b: 이 칸 앞에 끼움
  if (from >= 0 && (b === from || b - 1 === from)) return { to: from };   // 바로 옆 = 제자리
  if (has(side) && !used(side) && sameRow(side, cell)) return { to: side, empty: true };   // 옆이 빈 칸이면 거기로
  if (from >= 0 && from < b) return { to: b - 1 };
  return has(b) ? { to: b, empty: !used(b) } : { to: cell, swap: true };
}
/// from → to 로 놓을 때 p 칸 버튼이 갈 자리
function dropPos(p, from, to, empty, swap) {
  if (to < 0 || to === from || empty) return p;
  if (swap) return p === to ? from : p;
  return from < to && p > from && p <= to ? p - 1 : from > to && p >= to && p < from ? p + 1 : p;
}
/// 누르고 있는 사이 값(볼륨 % 등)이 바뀌면 버튼이 새로 그려져서, 처음 누른 el은 화면에서 빠져 있을 수 있음 → 지금 화면의 그 칸 버튼
const liveKey = el => el.isConnected ? el : $(`.grid:not(.ghost) .key[data-pos="${el.dataset.pos}"]`) || el;
function startKeyDrag(el, x, y) {
  el = liveKey(el);
  if (!el.isConnected) return;   // 그 사이 사라진 버튼 (빠진 버튼은 크기가 0이라 크고 깨져 보였음)
  const from = +el.dataset.pos, r = el.getBoundingClientRect();
  const src = ctxNow(), srcKey = keyAt(from), srcId = srcKey?.id;
  const srcAuto = inFolder() && !!contOf().auto;
  const canLeave = !srcAuto && !srcKey?._pinned;   // 자동 폴더 안 버튼은 그 폴더 안에서만
  // 크기는 줄어들거나 커지는 중이 아닌 원래 크기로
  const gw = el.offsetWidth || r.width, gh = el.offsetHeight || r.height, gl = r.left + (r.width - gw) / 2, gt = r.top + (r.height - gh) / 2;
  const es = getComputedStyle(el), ghost = el.cloneNode(true);
  // 복제본에는 캔버스 그림이 안 따라옴 → 그대로 옮겨 그림 (리퀴드 유리, 멈춰 둔 움짤)
  const cvs = ghost.querySelectorAll('canvas');
  el.querySelectorAll('canvas').forEach((c, i) => { try { if (c.width && c.height) cvs[i].getContext('2d').drawImage(c, 0, 0); } catch (_) { } });
  ghost.classList.add('ghostkey');
  ghost.classList.remove('down', 'selk', 'lifting');
  // 여백(%)은 부모 너비 기준이라 창에 붙이면 커짐 → 지금 값(px)으로 고정
  Object.assign(ghost.style, { left: gl + 'px', top: gt + 'px', width: gw + 'px', height: gh + 'px', padding: es.padding, fontFamily: es.fontFamily });
  ghost.style.setProperty('--tile', es.getPropertyValue('--tile').trim() || gw + 'px');
  ghost.style.setProperty('--tileH', gh + 'px');
  document.body.appendChild(ghost);
  S.sliding = true;   // 끄는 동안 밀어서 넘기기 안 함
  S.carrying = true;
  let grid, slots = [], to = -1, toEmpty = false, swap = false, last = { x, y }, mark = null;
  const here = () => sameCtx(ctxNow(), src);
  // 칸 위치는 처음 배치 기준으로 (비켜 준 키 때문에 목표 칸이 흔들리지 않게)
  const measure = () => {
    grid = $('.grid');
    if (!grid) { slots = []; return; }
    slots = $$('[data-pos]', grid).filter(c => +c.dataset.pos >= 0).map(c => ({ el: c, pos: +c.dataset.pos, rect: c.getBoundingClientRect(), x: c.offsetLeft, y: c.offsetTop }));
    if (here()) $(`[data-pos="${from}"]`, grid)?.classList.add('lifting');
  };
  const rectOf = pos => slots.find(c => c.pos === pos)?.rect;
  const slotOf = pos => slots.find(c => c.pos === pos);
  // 다른 곳에 놓을 때: 놓은 칸부터 다음 빈 칸까지 한 칸씩 밀림 (빈 칸이 없으면 맞바꿈)
  const chain = () => {
    const ps = slots.map(c => c.pos).sort((a, b) => a - b), i = ps.indexOf(to);
    if (i < 0) return null;
    for (let j = i + 1; j < ps.length; j++) if (!slotOf(ps[j]).el.dataset.id) return ps.slice(i, j + 1);
    return null;
  };
  const newPos = p => {
    if (to < 0 || toEmpty) return p;
    if (here()) return dropPos(p, from, to, false, swap);
    if (swap) return p;
    const ch = chain();
    const i = ch ? ch.indexOf(p) : -1;
    return i >= 0 && i < ch.length - 1 ? ch[i + 1] : p;
  };
  const reflow = () => {
    for (const c of slots) {
      if (!c.el.dataset.id || (here() && c.pos === from)) continue;
      const np = newPos(c.pos), b = slotOf(np);
      c.el.style.translate = np !== c.pos && b ? `${b.x - c.x}px ${b.y - c.y}px` : '';
    }
    // 놓을 자리 표시: 맞바꿈은 칸 전체 테두리, 끼워 넣기는 버튼 사이 막대
    mark?.remove(); mark = null;
    const t = slotOf(to);
    if (!grid || !t || toEmpty || (here() && to === from)) return;
    mark = document.createElement('i');
    mark.className = 'dropmark ' + (swap ? 'swap' : 'ins');
    const w = t.el.offsetWidth, h = t.el.offsetHeight, gap = parseFloat(getComputedStyle(grid).columnGap) || 0;
    Object.assign(mark.style, swap ? { left: t.x + 'px', top: t.y + 'px', width: w + 'px', height: h + 'px' }
      : { left: (here() && from < to ? t.x + w + gap / 2 : t.x - gap / 2) + 'px', top: t.y + 'px', height: h + 'px' });
    grid.append(mark);
  };
  // ----- 넘기기 -----
  let dwell = null, wheelAt = 0;
  const after = () => { to = -1; measure(); setTimeout(() => { if (ghost.isConnected) { measure(); reflow(); } }, 240); };
  const flip = d => {
    const info = pagesInfo();
    if (!info.sub && !canLeave) return false;
    const before = info.cur;
    flipSub(d);
    if (pagesInfo().cur === before) return false;
    after();
    return true;
  };
  const goBack = () => {
    if (!canLeave || !inFolder()) return;
    S.folders.pop(); S.sub = 0; S.sel = null;
    rerender(); after();
  };
  const clearDwell = () => { if (dwell) { clearTimeout(dwell.t); dwell.el?.classList.remove('dwell'); grid?.classList.remove('edgeL', 'edgeR'); dwell = null; } };
  const startDwell = (kind, el2, fn) => {
    if (dwell?.kind === kind && dwell.el === el2) return;
    clearDwell();
    dwell = { kind, el: el2 };
    if (kind === 'L') grid?.classList.add('edgeL'); else if (kind === 'R') grid?.classList.add('edgeR'); else el2?.classList.add('dwell');
    const run = () => { fn(); if (dwell) { const k = dwell.kind; clearDwell(); if (k === 'L' || k === 'R') checkEdge(last.x, last.y); } };
    dwell.t = setTimeout(run, 600);
  };
  const checkEdge = (cx, cy) => {
    if (!grid) return clearDwell();
    const g = grid.getBoundingClientRect(), edge = Math.max(18, Math.min(40, g.width * 0.07));
    const inY = cy >= g.top - 40 && cy <= g.bottom + 40;
    const nav = document.elementFromPoint(cx, cy)?.closest('[data-nav]');
    if (nav && grid.contains(nav)) {
      const n = nav.dataset.nav;
      if (n === 'back') { if (canLeave) return startDwell('back', nav, goBack); return clearDwell(); }
      if (n === 'next' || n === 'prev') return startDwell(n, nav, () => flip(n === 'next' ? 1 : -1));
    }
    if (inY && cx < g.left + edge) return startDwell('L', null, () => flip(-1));
    if (inY && cx > g.right - edge) return startDwell('R', null, () => flip(1));
    clearDwell();
  };
  const wheel = e => {
    e.preventDefault(); e.stopPropagation();
    const now = Date.now();
    if (now - wheelAt < 300 || Math.abs(e.deltaY) < 1) return;
    wheelAt = now;
    clearDwell();
    flip(e.deltaY > 0 ? 1 : -1);
  };
  // ----- 움직이기 -----
  const move = e => {
    e.preventDefault?.();
    last = { x: e.clientX, y: e.clientY };
    ghost.style.transform = `translate(${e.clientX - x}px, ${e.clientY - y}px)`;
    checkEdge(e.clientX, e.clientY);
    // 들고 있는 버튼의 한가운데가 놓인 칸 (칸 사이 틈은 가까운 칸)
    const mx = gl + gw / 2 + e.clientX - x, my = gt + gh / 2 + e.clientY - y, near = 8;
    const c = slots.find(c => mx >= c.rect.left && mx <= c.rect.right && my >= c.rect.top && my <= c.rect.bottom)
      || slots.find(c => mx >= c.rect.left - near && mx <= c.rect.right + near && my >= c.rect.top - near && my <= c.rect.bottom + near);
    if (!c) return;
    const f = here() ? from : -1;
    if (c.pos !== f && c.el.dataset.id && !movable(keyAt(c.pos))) return;
    const r = dropRule(c.pos, (mx - c.rect.left) / c.rect.width, f, p => !!slotOf(p), p => !!slotOf(p)?.el.dataset.id, (a, b) => slotOf(a)?.y === slotOf(b)?.y);
    if (r.to === to && !!r.empty === toEmpty && !!r.swap === swap) return;
    to = r.to; toEmpty = !!r.empty; swap = !!r.swap;
    reflow();
  };
  const up = e => {
    removeEventListener('pointermove', move); removeEventListener('pointerup', up); removeEventListener('pointercancel', up);
    removeEventListener('wheel', wheel, { capture: true });
    clearDwell();
    S.sliding = false; S.carrying = false;
    suppressUntil = Date.now() + 350;
    mark?.remove();
    const fin = () => { ghost.remove(); $$('.key.lifting').forEach(n => n.classList.remove('lifting')); for (const c of slots) c.el.style.translate = ''; };
    // 편집 화면: 서랍(오른쪽 목록)에 놓으면 서랍에 넣기
    if (S.edit && e?.type === 'pointerup' && here() && document.elementFromPoint(e.clientX, e.clientY)?.closest('.lib')) { fin(); return keyToDrawer(from); }
    if (e?.type === 'pointercancel' || to < 0 || (here() && to === from)) {
      to = -1; reflow();
      ghost.style.transition = 'transform .15s ease-out';
      if (here()) ghost.style.transform = 'none';
      else { ghost.style.transition = 'opacity .15s'; ghost.style.opacity = '0'; }
      setTimeout(fin, 160);
      if (!here()) { Object.assign(S, { page: src.page, folders: [...src.folders], pinned: src.pinned, sub: 0 }); rerender(); }
      return;
    }
    // 놓은 칸으로 쏙 들어간 뒤 저장
    const b = rectOf(to);
    ghost.style.transition = 'transform .15s ease-out';
    ghost.style.transform = b ? `translate(${b.left + b.width / 2 - gl - gw / 2}px, ${b.top + b.height / 2 - gt - gh / 2}px)` : 'none';
    const f = from, t = to, empty = toEmpty, sw = swap, same = here(), ch = same || sw ? null : chain();
    setTimeout(() => {
      edit(cfg => {
        if (same) {
          const c = contOf(cfg);
          if (c.auto) return placeInAuto(c, f, t, empty, sw);
          const k = c.keys, moving = k[f];
          if (!moving) return;
          const rest = Object.keys(k).map(Number).filter(p => p !== f).map(p => [p, dropPos(p, f, t, empty, sw), k[p]]).filter(([p, np]) => np !== p);
          delete k[f];
          for (const [p] of rest) delete k[p];
          for (const [, np, v] of rest) k[np] = v;
          k[t] = moving;
          return;
        }
        const sc = contAt(cfg, src), tc = contOf(cfg);
        const moving = sc.keys?.[f];
        if (!moving || moving.id !== srcId) return;
        delete sc.keys[f];
        tc.keys ??= {};
        if (!empty && tc.keys[t]) {
          if (ch) { for (let i = ch.length - 1; i > 0; i--) { if (tc.keys[ch[i - 1]]) tc.keys[ch[i]] = tc.keys[ch[i - 1]]; } }
          else sc.keys[f] = tc.keys[t];   // 이 화면에 빈 칸이 없으면 맞바꿈
        }
        tc.keys[t] = moving;
      }, { inspector: false });
      if (S.edit) { S.sel = t; drawInspector?.(); }
      fin();
    }, 160);
  };
  measure();
  ghost.style.transform = 'none';
  addEventListener('pointermove', move, { passive: false });
  addEventListener('pointerup', up);
  addEventListener('pointercancel', up);
  addEventListener('wheel', wheel, { passive: false, capture: true });
}

/// 자동 폴더(멀티뷰 등) 안에서 옮기기: 버튼마다 자리를 폴더에 기억 (place: {id: 칸})
function placeInAuto(c, f, t, empty, swap) {
  const items = placeAuto(c, S.state.dyn?.[c.id], dev()?.cols || 5);
  const place = {};
  for (const [p, k] of items) place[k.id] = p === f ? t : dropPos(p, f, t, empty, swap);
  c.place = place;
}

const flipSub = d => flipTo((S.subPages > 1 ? S.sub : S.page) + d);
/// i번째 장으로 (폴더가 여러 장이면 폴더 안의 장, 아니면 페이지)
function flipTo(i) {
  let d;
  const bg0 = pageBg(), fit0 = fitKey(pageFit());
  if (S.subPages > 1) { const k = Math.max(0, Math.min(S.subPages - 1, i)); if (k === S.sub) return; d = k > S.sub ? 1 : -1; S.sub = k; }
  else if (!inFolder() && (prof()?.pages.length || 1) > 1) { const k = Math.max(0, Math.min(prof().pages.length - 1, i)); if (k === S.page) return; d = k > S.page ? 1 : -1; S.page = k; }
  else return;
  if (S.edit) { S.sel = null; renderEditor(); } else render();
  const g = $('.grid');
  if (!g) return;
  // 배경이 같으면(하나로·같은 그림) 배경은 제자리, 버튼만 들어옴 (예전엔 배경까지 같이 밀려 반대로 튀어 보였음)
  if (bg0 && pageBg() === bg0 && fitKey(pageFit()) === fit0) {
    const unpin = pinBg(g, bg0), lq = !!g.querySelector('canvas.klq'), w = g.offsetWidth * 0.12 * d;
    slideAnim([{ el: g, from: w, to: 0 }], 200, EASE_OUT, lq, () => { g.style.transform = ''; unpin(); if (lq) { g._lqdx = 0; lqPlace(g); } });
    return;
  }
  g.classList.add(d > 0 ? 'flipR' : 'flipL'); setTimeout(() => g.classList.remove('flipR', 'flipL'), 220);
}
/// 지금 넘길 수 있는 장: {total, cur, sub(폴더 안의 장인지)}
function pagesInfo() {
  if (S.subPages > 1) return { total: S.subPages, cur: S.sub, sub: true };
  if (!inFolder() && !S.pinned) return { total: prof()?.pages.length || 1, cur: S.page, sub: false };
  return { total: 1, cur: 0, sub: false };
}
/// i번째 장의 칸 HTML (상태를 잠깐 바꿔서 그리고 되돌림)
function pageHTMLAt(i, sub) {
  const save = [S.page, S.sub, S.subPages];
  if (sub) S.sub = i; else S.page = i;
  const h = gridHTML(cells()), bg = pageBg(), fit = pageFit();
  [S.page, S.sub, S.subPages] = save;
  return { h, bg, fit };
}

/// 옆으로 밀어서 넘기기: 화면이 손가락을 그대로 따라오고, 옆 장이 붙어서 들어옴.
/// 놓았을 때 4분의 1 넘게 밀었거나 빠르게 튕기면 넘어가고, 아니면 제자리로. 처음·끝 장에서는 고무줄처럼 조금만 밀림.
let swipeMouse = null, swipeMouseBound = false;
/// 리퀴드·리빌: 마우스(폰은 누른 자리)를 빛이 따라감. 가만히 있으면 아무것도 안 함
(() => {
  let cur = null, raf = 0, last = null, release = 0;
  const put = () => {
    raf = 0;
    if (!last) return;
    const { el, x, y } = last, r = el.getBoundingClientRect();
    if (!r.width || !r.height) return;
    const pct = v => Math.round(Math.max(0, Math.min(1, v)) * 50) * 2 + '%';
    el.style.setProperty('--mx', pct((x - r.left) / r.width));
    el.style.setProperty('--my', pct((y - r.top) / r.height));
  };
  const off = () => { if (cur) { cur.classList.remove('lit'); cur.style.removeProperty('--mx'); cur.style.removeProperty('--my'); } cur = null; last = null; };
  const on = e => {
    const el = e.target.closest?.('.key.reflective:not(.off), .key.fx-reveal:not(.off)');
    if (release) { clearTimeout(release); release = 0; }
    if (el !== cur) { off(); cur = el; el?.classList.add('lit'); }
    if (!el) return;
    last = { el, x: e.clientX, y: e.clientY };
    if (!raf) raf = requestAnimationFrame(put);
  };
  addEventListener('pointermove', e => { if (e.pointerType === 'mouse' || e.buttons) on(e); }, { passive: true });
  addEventListener('pointerdown', on, { passive: true });
  addEventListener('pointerup', e => { if (e.pointerType !== 'mouse') { clearTimeout(release); release = setTimeout(off, 350); } }, { passive: true });
  document.addEventListener('pointerleave', off);
  addEventListener('pointercancel', off);
  addEventListener('blur', off);
  // 토널: 누른 자리에서 물결
  addEventListener('pointerdown', e => {
    const el = e.target.closest?.('.key.fx-tonal');
    if (!el) return;
    const r = el.getBoundingClientRect(), s = document.createElement('span');
    s.className = 'rip';
    s.style.left = (e.clientX - r.left) + 'px'; s.style.top = (e.clientY - r.top) + 'px';
    el.appendChild(s); setTimeout(() => s.remove(), 650);
  }, { passive: true });
})();
/// 앰비언트: 움직이는 그림(GIF·WebP)이 든 버튼만 0.3초마다 지금 장면의 색을 다시 봄 (화면에 있을 때만, 작은 그림으로)
(() => {
  const c = document.createElement('canvas'); c.width = c.height = 8;
  const g = c.getContext('2d', { willReadFrequently: true });
  setInterval(() => {
    if (document.hidden) return;
    for (const el of document.querySelectorAll('.key.fx-ambient .ico img')) {
      if (!/\.(gif|webp)(\?|$)/i.test(el.src) || !el.complete || !el.naturalWidth) continue;
      try {
        g.clearRect(0, 0, 8, 8); g.drawImage(el, 0, 0, 8, 8);
        const d = g.getImageData(0, 0, 8, 8).data; let r = 0, gg = 0, b = 0, n = 0;
        for (let i = 0; i < d.length; i += 4) { const a = d[i + 3] / 255; r += d[i] * a; gg += d[i + 1] * a; b += d[i + 2] * a; n += a; }
        if (n > 0) el.closest('.key').style.setProperty('--amb', glowHex(rgbHex(r / n, gg / n, b / n)));
      } catch (_) { }
    }
  }, 300);
})();
/// 고무줄: 끌수록 덜 따라옴 (손가락의 절반 아래, 최대 화면의 1/4쯤)
const rubber = (d, dim = 600) => Math.sign(d) * (1 - 1 / (Math.abs(d) * 0.55 / dim + 1)) * dim * 0.45;
/// 스크롤 끝에서 더 끌면 고무줄처럼 늘어나고 놓으면 튕겨 돌아옴 (설정·목록·편집 화면). 손가락·마우스 휠 모두
(() => {
  const SEL = '.setpage, .cfmain, .overlay .cfgbox:not(.wide), .lib .list, .ed-narrow .ed, body.touch .ed, .sheet:not(:has(.cfgbox.wide))';
  const scOf = el => {
    let sc = el?.closest?.(SEL);
    while (sc && sc.scrollHeight <= sc.clientHeight + 1) sc = sc.parentElement?.closest(SEL);
    return sc;
  };
  const atTop = sc => sc.scrollTop <= 0, atEnd = sc => sc.scrollTop + sc.clientHeight >= sc.scrollHeight - 1;
  const back = sc => { sc.style.transition = 'translate .45s cubic-bezier(.2,1.5,.4,1)'; sc.style.translate = ''; setTimeout(() => { if (!sc._rb) sc.style.transition = ''; }, 460); };
  let t = null;
  addEventListener('touchstart', e => { const sc = scOf(e.target); t = sc && e.touches.length === 1 ? { sc, y: e.touches[0].clientY, base: null } : null; }, { passive: true });
  addEventListener('touchmove', e => {
    if (!t || S.carrying || S.swiping || S.sliding) return;
    const y = e.touches[0].clientY, sc = t.sc;
    const pull = (y > t.y && atTop(sc)) || (y < t.y && atEnd(sc)) || t.base != null;
    if (!pull) { t.y = y; return; }
    if (t.base == null) t.base = y;
    const d = y - t.base;
    if ((d > 0 && !atTop(sc)) || (d < 0 && !atEnd(sc)) || d === 0) { t.base = null; sc.style.translate = ''; sc._rb = false; return; }
    e.preventDefault();
    sc._rb = true; sc.style.transition = 'none'; sc.style.translate = `0 ${rubber(d, sc.clientHeight)}px`;
  }, { passive: false });
  const done = () => { if (t?.sc._rb) { t.sc._rb = false; back(t.sc); } t = null; };
  addEventListener('touchend', done); addEventListener('touchcancel', done);
  // 마우스 휠: 끝에서 더 굴리면 조금 밀렸다가 멈추면 돌아옴
  addEventListener('wheel', e => {
    const sc = scOf(e.target); if (!sc || e.ctrlKey) return;
    if (!((e.deltaY < 0 && atTop(sc)) || (e.deltaY > 0 && atEnd(sc)))) return;
    sc._wo = Math.max(-1, Math.min(1, (sc._wo || 0) - e.deltaY / 900));
    sc._rb = true; sc.style.transition = 'translate .08s linear'; sc.style.translate = `0 ${rubber(sc._wo * 600, sc.clientHeight)}px`;
    clearTimeout(sc._wt); sc._wt = setTimeout(() => { sc._wo = 0; sc._rb = false; back(sc); }, 140);
  }, { passive: true });
})();

function bindSwipe(area) {
  let t = null;   // 진행 중인 터치·마우스 끌기
  const reset = () => {
    if (t) {
      if (t.raf) cancelAnimationFrame(t.raf);
      t.stopAnim?.();
      for (const g of t.ghosts || []) g?.remove(); t.unpin?.();
      if (t.lq && t.grid?.isConnected) { t.grid._lqdx = 0; lqPlace(t.grid); }
    }
    t = null; S.swiping = false;
  };
  const place = (dx, anim, spring) => {
    const tr = anim ? (spring ? 'transform .42s cubic-bezier(.2,1.45,.4,1)' : 'transform .24s cubic-bezier(.2,.8,.2,1)') : 'none';
    // 배경 고정: 배경은 버튼판 뒤 고정 판(bgLayer)에 깔려 있고 버튼판들은 배경 없이 움직임
    // (예전엔 판마다 배경 위치를 반대로 밀어 맞췄는데, 손을 뗀 뒤 돌아가는 동안·아이폰에서 배경이 같이 움직여 보였음)
    // 리퀴드 버튼이 있으면 버튼판 위치와 버튼 속 배경을 한 장면에서 같이 바꿈 (JS로 움직임)
    if (t.lq) {
      t.stopAnim?.(); t.stopAnim = null;
      const items = [[t.grid, 0], [t.ghosts[0], -t.dist], [t.ghosts[1], t.dist]].filter(([el]) => el);
      if (!anim) { t.cur = dx; if (!t.raf) t.raf = requestAnimationFrame(() => { t && (t.raf = 0, slideSet(items.map(([el, o]) => ({ el, x: t.cur + o })), true)); }); return; }
      if (t.raf) { cancelAnimationFrame(t.raf); t.raf = 0; }
      const from = t.cur ?? 0; t.cur = dx;
      t.stopAnim = slideAnim(items.map(([el, o]) => ({ el, from: from + o, to: dx + o })), spring ? 420 : 240, spring ? EASE_BACK : EASE_OUT, true);
      return;
    }
    const set = (el, x) => { if (el) { el.style.transition = tr; el.style.transform = `translate3d(${x}px,0,0)`; } };
    set(t.grid, dx); set(t.ghosts[0], dx - t.dist); set(t.ghosts[1], dx + t.dist);
  };
  const ghost = (i) => {
    if (i < 0 || i >= t.info.total) return null;
    const { h, bg, fit } = pageHTMLAt(i, t.info.sub);
    const g = document.createElement('div');
    g.className = 'grid ghost';
    g.setAttribute('style', t.grid.getAttribute('style') || '');
    g._ext = t.grid._ext; g.classList.toggle('bgext', t.grid.classList.contains('bgext'));   // 옆 장도 여백까지 늘린 배경
    g.innerHTML = h; paintBg(g, t.fixBg || bg, t.fixBg ? t.grid._fit : fit);
    if (t.fixBg) g.classList.add('swfix');
    g.style.position = 'absolute'; g.style.margin = '0';
    g.style.left = t.grid.offsetLeft + 'px'; g.style.top = t.grid.offsetTop + 'px';
    area.appendChild(g);
    lqPlace(g);
    return g;
  };
  const begin = (x, y, ts, mouse, target) => {
    if (t?.settling) return;
    reset();
    if (S.sliding || S.bgAdj || target?.closest?.('.bgadj')) return;   // 배경 위치·크기 조절 중에는 넘기지 않음
    t = { x0: x, y0: y, lock: null, dx: 0, hist: [[x, ts]], mouse };
  };
  area.addEventListener('touchstart', e => {
    if (e.touches.length !== 1) { if (!t?.settling) reset(); return; }
    begin(e.touches[0].clientX, e.touches[0].clientY, e.timeStamp, false, e.target);
  }, { passive: true });
  // PC 마우스: 끌어서 넘기기. 편집 화면도 같음 (꾹 눌러 집어 올린 뒤에는 버튼 옮기기 → S.sliding이라 안 넘김)
  area.addEventListener('mousedown', e => {
    if (e.button !== 0 || S.placing) return;
    if (S.edit ? !e.target.closest('.grid') : e.target.closest('.pager, button:not(.key), input, select')) return;
    begin(e.clientX, e.clientY, e.timeStamp, true, e.target);
  });
  // 창 전체 마우스 이벤트는 한 번만 걸고, 지금 화면의 넘기기에 넘겨줌 (다시 그릴 때마다 쌓이지 않게)
  swipeMouse = {
    move: e => {
      if (!t?.mouse || t.settling) return;
      if (!(e.buttons & 1)) return end(e);
      move(e.clientX, e.clientY, e.timeStamp, e);
    },
    up: e => { if (t?.mouse) end(e); },
  };
  if (!swipeMouseBound) {
    swipeMouseBound = true;
    window.addEventListener('mousemove', e => swipeMouse?.move(e));
    window.addEventListener('mouseup', e => swipeMouse?.up(e));
  }
  area.addEventListener('touchmove', e => { if (t && !t.mouse) move(e.touches[0].clientX, e.touches[0].clientY, e.timeStamp, e); }, { passive: false });
  function move(px, py, ts, e) {
    if (!t || t.settling) return;
    const p = { clientX: px, clientY: py }, dx = p.clientX - t.x0, dy = p.clientY - t.y0;
    if (!t.lock) {
      if (Math.abs(dx) < 8 && Math.abs(dy) < 8) return;
      // 옆으로 먼저 움직였을 때만 넘기기 (슬라이더를 위아래로 끄는 중이면 안 함)
      const info = pagesInfo();
      if (S.sliding || Math.abs(dx) < Math.abs(dy) || info.total < 2) { t.lock = 'no'; return; }
      t.lock = 'x'; t.info = info;
      t.grid = $('.grid', area);
      if (!t.grid) { t.lock = 'no'; return; }
      t.dist = area.clientWidth;
      // 배경 하나로이거나 옆 장들과 배경이 같으면: 배경은 제자리에 두고 키만 넘어가게 (place에서 배경 위치를 반대로 밂)
      const bgNow = pageBg(), near = [info.cur - 1, info.cur + 1].filter(i => i >= 0 && i < info.total);
      if (bgNow && (bgOne() || near.every(i => { const o = pageHTMLAt(i, info.sub); return (o.bg || '') === bgNow && fitKey(o.fit) === fitKey(t.grid._fit); }))) {
        t.fixBg = bgNow;
        t.unpin = pinBg(t.grid, bgNow);   // 버튼판 자리에 배경만 있는 고정 판, 버튼판(과 옆 장)은 자기 배경을 숨김
      }
      t.ghosts = [ghost(info.cur - 1), ghost(info.cur + 1)];
      t.lq = !!t.fixBg && [t.grid, ...t.ghosts].some(g => g?.querySelector('canvas.klq'));
      t.x0 = p.clientX;   // 잠긴 지점부터 따라가야 툭 튀지 않음
      S.swiping = true;
      cancelPress();
    }
    if (t.lock !== 'x') return;
    e.preventDefault();
    let d = p.clientX - t.x0;
    if ((d > 0 && !t.ghosts[0]) || (d < 0 && !t.ghosts[1])) d = rubber(d, t.dist);   // 끝 장: 고무줄
    t.dx = d;
    t.hist.push([p.clientX, ts]);
    if (t.mouse) while (ts - t.hist[0][1] > 100) t.hist.shift(); else if (t.hist.length > 6) t.hist.shift();
    place(d, false);
  }
  function end(e) {
    if (!t || t.lock !== 'x' || t.settling) { if (t && !t.settling) reset(); return; }
    suppressUntil = Date.now() + 400;
    const h = t.hist, a = h[0], b = h[h.length - 1];
    let v = b[1] > a[1] ? (b[0] - a[0]) / (b[1] - a[1]) : 0;   // px/ms
    if (t.mouse && e.timeStamp - b[1] > 100) v = 0;   // 멈췄다가 뗌
    // 마우스는 넓은 화면에서도 조금만 밀면 넘어감 (PC 버튼판 SwipeRule과 같은 기준)
    const far = t.mouse ? Math.min(90, t.dist * 0.25) : t.dist * 0.25, fast = t.mouse ? 0.3 : 0.45;
    let dir = 0;
    if ((t.dx < -far || v < -fast) && !(t.mouse && (t.dx >= 0 || v >= fast)) && t.ghosts[1]) dir = 1;
    else if ((t.dx > far || v > fast) && !(t.mouse && (t.dx <= 0 || v <= -fast)) && t.ghosts[0]) dir = -1;
    t.settling = true;
    place(dir === 0 ? 0 : -dir * t.dist, true, dir === 0);
    const tt = t;
    setTimeout(() => {
      if (t !== tt) return;
      if (dir) {
        if (tt.info.sub) S.sub = tt.info.cur + dir; else S.page = tt.info.cur + dir;
        if (S.edit) S.sel = null;
      }
      tt.grid.style.transition = 'none'; tt.grid.style.transform = '';
      reset();
      if (dir) { if (S.edit) renderEditor(); else renderGrid(); }
    }, dir === 0 ? 430 : 250);
  }
  area.addEventListener('touchend', e => { if (t && !t.mouse) end(e); });
  area.addEventListener('touchcancel', e => { if (t && !t.mouse) end(e); });
  area.addEventListener('wheel', e => {
    if (e.defaultPrevented || e.ctrlKey || S.bgAdj) return;
    if (area.matches('.canvas') && area.closest('.ed-narrow, body.touch') && !e.target.closest('.grid')) return;
    if (!S.edit && e.target.closest('.key.slider')) return;
    if (Math.abs(e.deltaY) < 20 && !(e.deltaMode && e.deltaY)) return;
    e.preventDefault();
    const d = e.deltaY > 0 ? 1 : -1, before = pagesInfo().cur;
    flipSub(d);
    const info = pagesInfo();
    if (info.total > 1 && info.cur === before) { const g = $('.grid', area); if (g && !g.classList.contains('bump')) { g.style.setProperty('--bump', (d > 0 ? -1 : 1) * 18 + 'px'); g.classList.add('bump'); setTimeout(() => g.classList.remove('bump'), 450); } }
  }, { passive: false });
}

// ---------------- '톡' 진동 (폰) ----------------
// 안드로이드: navigator.vibrate. 아이폰(웹엔 진동 API 없음): 숨긴 스위치(<input switch>)를 손가락 이벤트 안에서 눌러 시스템 '톡'을 냄 (iOS 18 이상)
// 손가락 이벤트(눌림 · 뗌 · click) 안에서 불러야 울림. 타이머 안에선 아이폰은 안 울림. 기기마다 설정 › 버튼판 '진동'으로 끔
const hapticOn = () => localStorage.getItem('deck.haptic') !== '0';
const isIPhone = /iPhone|iPod/.test(navigator.userAgent);
let hapEl = null;
function haptic(ms = 8) {
  if (!hapticOn()) return;
  if (navigator.vibrate) { try { navigator.vibrate(ms); } catch (_) { } return; }
  if (!isIPhone) return;
  if (!hapEl) {
    hapEl = document.createElement('label');
    hapEl.setAttribute('aria-hidden', 'true');
    hapEl.style.cssText = 'position:fixed;left:0;top:0;width:1px;height:1px;opacity:0;overflow:hidden;pointer-events:none;z-index:-1';
    hapEl.innerHTML = '<input type="checkbox" switch tabindex="-1" style="pointer-events:none">';
    document.body.appendChild(hapEl);
  }
  try { hapEl.click(); } catch (_) { }
}
// 아이폰: 겹친 스위치를 누른 click은 여기서 막고 그 버튼에 같은 click을 다시 보냄 (각 버튼 처리는 e.target이 버튼인 것처럼)
// 스위치가 켜지고 꺼지는 건 그대로라 '톡'은 남
addEventListener('click', e => {
  const t = e.target;
  if (t?.classList?.contains('hapin') && e.isTrusted) {
    e.stopPropagation();
    const host = t.parentElement;
    if (host) host.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, view: window, clientX: e.clientX, clientY: e.clientY, screenX: e.screenX, screenY: e.screenY, detail: e.detail }));
  }
}, true);
// 아이폰 스위치는 밀어도 켜지고 꺼짐(→ '톡'): 손가락을 끄는 곳(버튼판 버튼 · 트랙패드, 스크롤 없는 곳)에선 끄는 동안 스위치가 못 받게
// 움직임을 막으면 스위치 자체 처리가 안 돌고, 손가락 처리(pointer)는 그대로. 움직였으면 뗄 때도 막음 → 톡(누르기)에서만 울림
let hapT = null;
const hapDragZone = t => t?.classList?.contains('hapin') && !!t.closest('.key, .tpad') && !t.closest('.ed .canvas');
addEventListener('touchstart', e => { const p = e.touches[0]; hapT = hapDragZone(e.target) && p ? { x: p.clientX, y: p.clientY, moved: false } : null; }, { passive: true, capture: true });
addEventListener('touchmove', e => {
  if (!hapT || !hapDragZone(e.target)) return;
  const p = e.touches[0];
  if (p && Math.hypot(p.clientX - hapT.x, p.clientY - hapT.y) > 8) hapT.moved = true;
  if (e.cancelable) e.preventDefault();
}, { passive: false, capture: true });
addEventListener('touchend', e => { if (hapT?.moved && hapDragZone(e.target) && e.cancelable) e.preventDefault(); if (!e.touches.length) hapT = null; }, { passive: false, capture: true });
// 아이폰 + 진동 켬: 누를 수 있는 것(버튼 등)에 스위치를 저절로 겹침 (새로 생기는 것도). 입력칸 · 고르기 · 슬라이더는 빼고
const HAP_SEL = 'button, [role="button"], a[href], summary, .pitem';
function hapCover(root) {
  if (!isIPhone || !hapticOn()) return;
  const list = root.matches?.(HAP_SEL) ? [root] : [];
  if (root.querySelectorAll) list.push(...root.querySelectorAll(HAP_SEL));
  for (const b of list) {
    if (b.disabled || b.querySelector(':scope > .hapin') || b.closest('.hapin')) continue;
    if (b.closest('.lib .list')) continue;   // 손가락으로 쓸어 넘기는 목록: 스위치를 겹치면 스크롤하다 눌리고 울림
    if (getComputedStyle(b).position === 'static') b.style.position = 'relative';
    b.insertAdjacentHTML('beforeend', HAP_IN);
  }
}
if (isIPhone) {
  const mo = new MutationObserver(ms => { for (const m of ms) for (const n of m.addedNodes) if (n.nodeType === 1 && !n.classList.contains('hapin')) hapCover(n); });
  addEventListener('DOMContentLoaded', () => { hapCover(document.body); mo.observe(document.body, { childList: true, subtree: true }); });
  if (document.body) { hapCover(document.body); mo.observe(document.body, { childList: true, subtree: true }); }
}
// 안드로이드 등: 버튼 · 스위치 · 고르기를 누를 때 '톡' (버튼판 보기의 버튼은 따로)
addEventListener('click', e => {
  if (!e.isTrusted || e.target === hapEl || hapEl?.contains(e.target) || e.target.classList?.contains('hapin')) return;
  const t = e.target.closest('button, label, select, input[type=checkbox], input[type=radio], .sw, .bsq, .fxsq, [data-act], [data-pick]');
  if (!t || t.closest('.tpad')) return;
  if (isIPhone && e.target.closest('input, textarea, select, .lib .search, .lib .list')) return;   // 아이폰: 숨은 스위치를 누르면 글 칸이 선택을 빼앗겨 키보드가 닫힘
  if (!S.edit && !S.setView && t.closest('.grid .key, .grid [data-nav]')) return;
  haptic();
}, true);

async function doPress(el, k, how, secs) {
  const a = how === 'press' ? (k.state && S.state.on?.[k.id] && k.state.action?.type && k.state.action.type !== 'none' ? k.state.action : k.action) : k.logic?.[how] || (how === 'hold' ? k.action : null);
  if (!a) return;
  if (how === 'press' || k.logic?.[how]) {
    if (a.type === 'folder' && !k.id.startsWith('__')) { S.folders.push(k.id); S.sub = 0; return render(); }
    if (a.type === 'nav') { if (a.to === 'next') flipSub(1); else if (a.to === 'prev') flipSub(-1); else { S.page = Math.max(0, Math.min((prof()?.pages.length || 1) - 1, (+a.page || 1) - 1)); S.folders = []; render(); } return; }
    if (a.type === 'pageIndicator' || a.type === 'none') return;
    if (a.type === 'trackpad') return openTrackpad(k);
    if (a.type === 'rgb' && a.mode === 'pick') return openColorPicker();
    if (a.type === 'timer' && how === 'press' && !secs && timerPick(a) && timerIdle(k)) return openTimerPick(el, k);
  }
  el.classList.add('busy');
  try {
    const r = await api('/api/press', { key: k.id, how, device: S.devId, folder: inFolder() ? S.folders.at(-1) : '', secs: secs || 0 });
    flash(el, r.ok);
    if (!r.ok) toast(r.message, true);
    if (a.type === 'profile') load();
  } catch (e) { flash(el, false); if (e.status !== 401) toast(e.data?.message || e.message || 'PC 연결 실패', true); }
  finally { el.classList.remove('busy'); }
}
// ---------------- 트랙패드 (폰 · 태블릿 → PC 마우스) ----------------
// 두 가지: ⓑ 리모컨(PC 모니터를 보면서 폰은 트랙패드만) · ⓐ 화면 보기(폰에 PC 화면, 커서는 늘 가운데, 화면 끝에선 화면이 멈추고 커서만)
// 손가락: 한 손가락 이동 · 톡 왼쪽 클릭 · 톡 뒤 바로 끌기 드래그 · 길게 누른 채 끌기 드래그
//  두 손가락 밀기 스크롤(튕기면 관성) · 두 손가락 톡 오른쪽 클릭 · 두 손가락 좌우 튕기기 뒤로/앞으로 · (화면 보기) 벌리기/오므리기 확대
//  세 손가락 톡 가운데 클릭 · 좌우 앱 전환 · 위 작업 보기 · 아래 바탕화면 / 네 손가락 톡 · 위 작업 보기 · 좌우 데스크톱 전환 · 아래 바탕화면
//  두 손가락 이상 동작은 손가락을 다 뗄 때까지 이어짐 (먼저 뗀 뒤 남은 손가락은 무시, 튕김 속도는 첫 손가락이 떨어지기 전 움직임으로)
// 아래: 내 버튼 줄(좌우로 끌면 룰렛처럼 돌고 튕기면 관성) + 왼쪽 · 오른쪽 클릭 버튼(고정, 누른 채 다른 손가락으로 끌면 드래그)
// 손가락 움직임은 웹소켓으로 PC에 바로 (Pad.cs → SendInput). 만지는 동안 PC 커서가 커짐 (손 떼고 2.5초 뒤 원래대로)
// 트랙패드 위쪽 아이콘 한 벌 (같은 24칸 · 같은 굵기, 세로 가운데 12)
const PAD_ICONS = {
  keyboard: 'M5.5 5.5h13a3 3 0 0 1 3 3v7a3 3 0 0 1 -3 3h-13a3 3 0 0 1 -3 -3v-7a3 3 0 0 1 3 -3z M6.75 10h.01 M10.25 10h.01 M13.75 10h.01 M17.25 10h.01 M8.5 14.5h7',
  monitor: 'M5.5 3.5h13a3 3 0 0 1 3 3v7a3 3 0 0 1 -3 3h-13a3 3 0 0 1 -3 -3v-7a3 3 0 0 1 3 -3z M12 16.5v4 M8 20.5h8',
  close: 'M5.5 5.5l13 13 M18.5 5.5l-13 13',
};
const padSvg = n => `<svg class="i" viewBox="0 0 24 24" stroke-width="1.8"><path d="${PAD_ICONS[n]}"/></svg>`;
const NO_PAD = ['folder', 'nav', 'trackpad', 'pageIndicator', 'none'];
function openTrackpad(k) {
  if ($('.tpad')) return;
  // 감도: 기기마다 저장 (트랙패드 안 '설정'에서). 처음엔 버튼 편집의 '속도'
  const P = (() => { let j = {}; try { j = JSON.parse(localStorage.getItem('deck.pad') || '{}'); } catch (_) { } return { sens: +j.sens || Math.max(0.3, Math.min(3, +k.action?.sens || 1)), acc: j.acc ?? 1, scr: +j.scr || 2.5 }; })();
  // 버튼 줄: 트랙패드 버튼에 고른 목록(action.padKeys, 순서대로)이 있으면 그것, 없으면 지금 페이지 버튼
  const padOk = x => x && !NO_PAD.includes(x.action?.type) && !isSlider(x) && !String(x.id).startsWith('__');
  const pool = (() => { const seen = new Set(), out = []; for (const pg of prof()?.pages || []) for (const x of allKeysIn(pg)) if (padOk(x) && !seen.has(x.id)) { seen.add(x.id); out.push(x); } return out; })();
  const liveK = () => pool.find(x => x.id === k.id) || (prof()?.pages || []).flatMap(pg => allKeysIn(pg)).find(x => x.id === k.id) || k;
  const pickMine = () => { const ids = liveK().action?.padKeys; return Array.isArray(ids) ? ids.map(id => pool.find(x => x.id === id)).filter(Boolean) : keyEntries(contOf()).map(x => x[1]).filter(padOk); };
  let mine = pickMine();
  const o = document.createElement('div');
  o.className = 'tpad';
  o.innerHTML = `<div class="tp-area"><canvas class="tp-cv"></canvas>${hapIn()}
      <div class="tp-top"><span class="tp-dot"></span><div class="tp-rng"></div><span class="tp-sp"></span>
        <button class="tp-kb" aria-label="키보드">${padSvg('keyboard')}</button><button class="tp-v" aria-label="화면 보기">${padSvg('monitor')}</button><button class="tp-x" aria-label="닫기">${padSvg('close')}</button></div></div>
    <div class="tp-bar"><div class="tp-wheel"><div class="tp-track"></div></div></div>
    <input class="tp-in" type="text" autocomplete="off" autocorrect="off" autocapitalize="off" spellcheck="false" enterkeyhint="enter" aria-label="PC로 입력">`;
  document.body.appendChild(o);
  const area = $('.tp-area', o), dot = $('.tp-dot', o), cv = $('.tp-cv', o), rng = $('.tp-rng', o);
  let closed = false;
  const now = () => performance.now();

  // ---- 연결: 끊기면 1초 뒤 다시 ----
  let ws = null, q = [];
  const open = () => {
    if (closed) return;
    ws = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/api/pad/ws');
    ws.binaryType = 'arraybuffer';   // 받은 순서 그대로 (영상은 순서가 중요)
    ws.onopen = () => { dot.classList.add('on'); if (q.length) { ws.send(q.join('\n')); q = []; } req = null; decReset(); pend = []; srv = cur = null; mseq = minSeq = 0; seqMode = false; ws.send('M'); };   // 모니터 목록이 오면 화면 보기 · 가두기 다시
    ws.onclose = () => { dot.classList.remove('on'); if (!closed) setTimeout(open, 1000); };
    ws.onerror = () => { };
    ws.onmessage = e => { if (typeof e.data === 'string') onText(e.data); else onFrame(e.data); };
  };
  const send = m => { if (ws?.readyState === 1) ws.send(m); else if (!'mszvar'.includes(m[0])) q.push(m); };   // 이동 · 화면 보기 · 가두기는 다시 이어질 때 새로
  let zAt = 0;
  const touchBig = () => { if (now() - zAt > 400) { zAt = now(); send('z'); } };   // PC 커서 크게 (만지는 동안)

  // ---- 움직임: 한 장면에 한 번만 모아서 보냄 (소수점은 남겨 뒀다가 다음에) ----
  let mx = 0, my = 0, sx = 0, sy = 0, raf = 0;
  const flush = () => {
    raf = 0;
    const ix = Math.trunc(mx), iy = Math.trunc(my), jx = Math.trunc(sx), jy = Math.trunc(sy);
    mx -= ix; my -= iy; sx -= jx; sy -= jy;
    if ((ix || iy) && ws?.readyState === 1) {
      mseq++; send(`m,${ix},${iy},${mseq}`);
      if (seqMode && view) { pend.push({ s: mseq, dx: ix, dy: iy }); if (pend.length > 300) pend.shift(); predict(); }   // 커서를 폰에서 먼저 옮김
    }
    if (jx || jy) send(`s,${jx},${jy}`);
  };
  const later = () => { if (!raf) raf = requestAnimationFrame(flush); };
  const scroll = (dx, dy) => { sx -= dx * P.scr; sy += dy * P.scr; later(); };   // 스크롤 배율 (손가락 1px → 휠 P.scr)   // 손가락을 따라 내용이 움직이게

  // ---- 스크롤 관성: 튕기면 더 굴러가다 서서히 멈춤, 손대면 바로 멈춤 ----
  let inert = 0;
  const stopInertia = () => { if (inert) cancelAnimationFrame(inert); inert = 0; };
  const startInertia = (vx, vy) => {
    stopInertia();
    if (Math.hypot(vx, vy) < 0.25) return;
    let t = now();
    const step = () => {
      const n = now(), dt = Math.min(40, n - t); t = n;
      scroll(vx * dt, vy * dt);
      const f = Math.pow(0.955, dt / 16); vx *= f; vy *= f;
      inert = Math.hypot(vx, vy) > 0.02 && !closed ? requestAnimationFrame(step) : 0;
    };
    inert = requestAnimationFrame(step);
  };

  // ---- 화면 보기 (ⓐ) ----
  // PC가 계속 보내 줌 (받은 것 알려 주면 다음 장): 보이는 곳보다 넓게(여유) + 범위 전체 저화질 바탕 → 화면이 움직여도 까만 곳 없이 바로
  let view = localStorage.getItem('deck.padView') === '1';
  let mons = [], all = null, range = +(localStorage.getItem('deck.padRange') ?? -1), zoom = 1;
  let cur = null;                 // PC 커서 자리 (보이는 것: PC가 알려 준 자리 + 아직 답 못 받은 이동)
  let mseq = 0, minSeq = 0, pend = [], srv = null, seqMode = false;   // 보낸 이동 번호 · 답 못 받은 이동 · PC가 마지막으로 알려 준 {x, y, s}
  // 이동마다 경계를 적용해야 가장자리에서 바로 반대로 움직일 수 있다.
  const cursorPoint = (x, y) => {
    let best = { x, y }, distance = Infinity;
    for (const m of range >= 0 && mons[range] ? [mons[range]] : mons) {
      const px = Math.max(m.x, Math.min(m.x + m.w - 1, x));
      const py = Math.max(m.y, Math.min(m.y + m.h - 1, y));
      const d = (px - x) ** 2 + (py - y) ** 2;
      if (d < distance) { best = { x: px, y: py }; distance = d; }
      if (!d) break;
    }
    return best;
  };
  const predict = () => {
    if (!srv) return;
    let p = cursorPoint(srv.x, srv.y);
    for (const move of pend) p = cursorPoint(p.x + move.dx, p.y + move.dy);
    setCur(p.x, p.y);
  };
  let frame = null, bg = null;    // 받은 그림 { img, x, y, w, h } (PC 화면 좌표)
  let req = null;                 // 지금 PC에 달라고 한 영역
  const R = () => (range >= 0 && mons[range]) || all;
  const areaSize = () => ({ w: area.clientWidth, h: area.clientHeight });
  /// 보이는 영역: 커서가 가운데, 범위 끝에선 멈춤 (범위보다 크면 가운데 맞춤)
  const viewRect = c => {
    const r = R(); if (!r) return null;
    const A = areaSize(), s = Math.min(A.w / r.w, A.h / r.h) * zoom, vw = A.w / s, vh = A.h / s;
    const px = c ? c.x : r.x + r.w / 2, py = c ? c.y : r.y + r.h / 2;
    const vx = vw >= r.w ? r.x - (vw - r.w) / 2 : Math.max(r.x, Math.min(r.x + r.w - vw, px - vw / 2));
    const vy = vh >= r.h ? r.y - (vh - r.h) / 2 : Math.max(r.y, Math.min(r.y + r.h - vh, py - vh / 2));
    return { x: vx, y: vy, w: vw, h: vh, s };
  };
  const padDpr = () => Math.min(3.5, devicePixelRatio || 1, Math.sqrt(5000000 / Math.max(1, area.clientWidth * area.clientHeight)));
  const MARGIN = 0.24;   // 보이는 곳 양옆 · 위아래로 더 받는 몫
  const want = force => {
    if (!view || closed || ws?.readyState !== 1) return;
    const r = R(), v = viewRect(cur); if (!r || !v) return;
    const dpr = padDpr();
    const rk = `${r.x},${r.y},${r.w},${r.h},${dpr}`;
    if (!force && req && req.rk === rk && Math.abs(req.s - v.s) / v.s < 0.2) {
      const mx = v.w * 0.1, my = v.h * 0.1;   // 받는 영역 안에 아직 여유가 있으면 그대로
      const ok = (v.x >= req.x + mx || req.x <= r.x) && (v.x + v.w <= req.x + req.w - mx || req.x + req.w >= r.x + r.w)
        && (v.y >= req.y + my || req.y <= r.y) && (v.y + v.h <= req.y + req.h - my || req.y + req.h >= r.y + r.h);
      if (ok) return;
    }
    const x0 = Math.max(r.x, Math.floor(v.x - v.w * MARGIN)), y0 = Math.max(r.y, Math.floor(v.y - v.h * MARGIN));
    const x1 = Math.min(r.x + r.w, Math.ceil(v.x + v.w * (1 + MARGIN))), y1 = Math.min(r.y + r.h, Math.ceil(v.y + v.h * (1 + MARGIN)));
    if (x1 - x0 < 16 || y1 - y0 < 16) return;
    let ow = Math.min(x1 - x0, Math.round((x1 - x0) * v.s * dpr)), oh = Math.min(y1 - y0, Math.round((y1 - y0) * v.s * dpr));
    const k = Math.min(1, 2560 / ow, 2560 / oh, Math.sqrt(3686400 / Math.max(1, ow * oh))); ow = Math.round(ow * k); oh = Math.round(oh * k);
    req = { x: x0, y: y0, w: x1 - x0, h: y1 - y0, s: v.s, rk };
    send(`v,${x0},${y0},${x1 - x0},${y1 - y0},${ow},${oh},${r.x},${r.y},${r.w},${r.h},${vidCap && !vidOff ? 1 : 0},${minSeq}`);
  };
  /// 고른 모니터 밖으로 커서 못 나가게 (폰에서 보내는 이동만. 전체 · 화면 보기 끄기 · 닫기 · 끊김이면 풀림)
  const sendClamp = () => { const m = view && range >= 0 && mons[range]; send(m ? `r,${m.x},${m.y},${m.w},${m.h}` : 'r'); };
  const fitCanvas = () => {
    const dpr = padDpr(), A = areaSize();
    if (cv.width !== Math.round(A.w * dpr) || cv.height !== Math.round(A.h * dpr)) { cv.width = Math.round(A.w * dpr); cv.height = Math.round(A.h * dpr); }
    return dpr;
  };
  const draw = () => {
    if (!view) return;
    const dpr = fitCanvas(), ctx = cv.getContext('2d');
    ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.fillStyle = '#000'; ctx.fillRect(0, 0, cv.width, cv.height);
    const v = viewRect(cur); if (!v) return;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.imageSmoothingQuality = 'high';
    for (const f of [bg, frame]) if (f) ctx.drawImage(f.img, (f.x - v.x) * v.s, (f.y - v.y) * v.s, f.w * v.s, f.h * v.s);   // 바탕(흐림) 위에 선명한 것
    // 커서 (사진에는 커서가 안 찍힘): 흰 화살표 + 검은 테두리
    if (cur) {
      const x = (cur.x - v.x) * v.s, y = (cur.y - v.y) * v.s;
      ctx.save(); ctx.translate(x, y); ctx.scale(1.15, 1.15);
      ctx.beginPath(); ctx.moveTo(0, 0); ctx.lineTo(0, 18); ctx.lineTo(4.5, 14); ctx.lineTo(7.5, 21); ctx.lineTo(10.5, 19.6); ctx.lineTo(7.6, 13); ctx.lineTo(13, 13); ctx.closePath();
      ctx.fillStyle = '#fff'; ctx.strokeStyle = '#000'; ctx.lineWidth = 1.4; ctx.fill(); ctx.stroke(); ctx.restore();
    }
  };
  let drawQ = 0;
  const redraw = () => { if (!drawQ) drawQ = requestAnimationFrame(() => { drawQ = 0; draw(); }); };
  const setCur = (x, y) => { if (cur && cur.x === x && cur.y === y) return; cur = { x, y }; want(); redraw(); };
  // 영상(H.264): 브라우저 영상 디코더로 풀기 (아이폰 iOS 16.4+ · 안드로이드 크롬). 안 되면 JPEG
  let vidCap = false, vidOff = false, dec = null, vq = [], vts = 0, kAt = 0;
  (async () => {
    try { if ('VideoDecoder' in window) vidCap = !!(await VideoDecoder.isConfigSupported({ codec: 'avc1.4d0028', optimizeForLatency: true })).supported; } catch (_) { }
    if (vidCap) want(true);
  })();
  const decReset = () => { try { if (dec && dec.state !== 'closed') dec.close(); } catch (_) { } dec = null; vq = []; };
  const askKey = () => { if (now() - kAt > 400) { kAt = now(); send('K'); } };
  const codecOf = d => {   // SPS(7)에서 프로파일 · 레벨 → 'avc1.xxxxxx'
    for (let i = 0; i + 6 < d.length; i++) if (d[i] === 0 && d[i + 1] === 0 && d[i + 2] === 1 && (d[i + 3] & 31) === 7) {
      const h = x => x.toString(16).padStart(2, '0'); return 'avc1.' + h(d[i + 4]) + h(d[i + 5]) + h(d[i + 6]);
    }
    return null;
  };
  const onVideo = (hb, data, key) => {
    if (key) {   // 키 프레임마다 디코더를 새로 (크기가 바뀌었을 수도)
      const c = codecOf(data); if (!c) return askKey();
      decReset();
      try {
        dec = new VideoDecoder({
          output: vf => { const h = vq.shift(); if (!h || !view || closed) { vf.close(); return; } frame?.img.close?.(); frame = { img: vf, x: h[0], y: h[1], w: h[2], h: h[3] }; if (!seqMode) setCur(h[4], h[5]); redraw(); },
          error: () => { decReset(); askKey(); },
        });
        dec.configure({ codec: c, optimizeForLatency: true });
      } catch (_) { decReset(); vidOff = true; want(true); return; }
    }
    if (!dec || dec.state !== 'configured') return askKey();
    vq.push(hb);
    try { dec.decode(new EncodedVideoChunk({ type: key ? 'key' : 'delta', timestamp: (vts += 16667), data })); } catch (_) { decReset(); askKey(); }
  };
  let fseq = 0, fshown = 0;
  const onFrame = async buf => {
    const hb = new Int32Array(buf, 0, 7);
    if (hb[6] !== 1) send('a');               // 받았다고 (망 속도 재기 · 다음 장)
    if (!view || closed) return;
    if (hb[6] >= 2) return onVideo(Array.from(hb), new Uint8Array(buf, 28), hb[6] === 3);
    if (hb[6] === 0 && dec) decReset();       // PC가 이번엔 JPEG로 (영상은 다음 키 프레임부터)
    const n = ++fseq;
    try {
      const img = await createImageBitmap(new Blob([new Uint8Array(buf, 28)], { type: 'image/jpeg' }));
      const fr = { img, x: hb[0], y: hb[1], w: hb[2], h: hb[3] };
      if (hb[6] === 1) { bg?.img.close?.(); bg = fr; }
      else if (n > fshown) { fshown = n; frame?.img.close?.(); frame = fr; if (!seqMode) setCur(hb[4], hb[5]); }
      else img.close?.();                      // 늦게 풀린 옛 사진
      redraw();
    } catch (_) { }
  };
  const onText = t => {
    if (t.startsWith('M,')) {
      try { const j = JSON.parse(t.slice(2)); mons = j.mons || []; all = j.all; seqMode = !!j.cursorSeq; } catch (_) { }
      if (range >= mons.length) range = -1;
      drawRange(); sendClamp(); want(true);
    } else if (t.startsWith('c,')) {
      if (!view) return;
      const p = t.split(',');
      if (p.length > 3) {   // 이 이동 번호까지 반영된 자리 → 그 뒤 이동만 더해서 보임
        const s = +p[3];
        if (s < minSeq || (srv && s < srv.s)) return;
        seqMode = true; srv = { x: +p[1], y: +p[2], s };
        pend = pend.filter(m => m.s > srv.s); predict();
      } else setCur(+p[1], +p[2]);
    }
    else if (t === 'V,0') { if (!vidOff) { vidOff = true; decReset(); want(true); } }   // PC가 영상 못 씀 → JPEG
  };
  const drawRange = () => {
    rng.innerHTML = view && mons.length > 1 ? mons.map((m, i) => `<button data-r="${i}" class="${range === i ? 'on' : ''}">${m.n || i + 1}번</button>`).join('') + `<button data-r="-1" class="${range < 0 ? 'on' : ''}">전체</button>` : '';
  };
  rng.addEventListener('click', e => {
    const b = e.target.closest('[data-r]'); if (!b) return;
    range = +b.dataset.r; zoom = 1; localStorage.setItem('deck.padRange', range); drawRange();
    const m = mons[range];
    if (m) {
      minSeq = ++mseq;
      cur = { x: Math.round(m.x + m.w / 2), y: Math.round(m.y + m.h / 2) };
      pend = []; srv = { ...cur, s: minSeq };
      send(`g,${cur.x},${cur.y},${minSeq}`);
    }
    sendClamp(); draw(); want(true);
  });
  const setView = v => {
    pend = []; srv = null;
    if (v && ws?.readyState === 1) minSeq = ++mseq;
    view = v; localStorage.setItem('deck.padView', v ? '1' : '0');
    o.classList.toggle('viewing', v); $('.tp-v', o).classList.toggle('on', v);
    drawRange(); sendClamp();
    if (v) { draw(); want(true); }
    else { send('v'); decReset(); frame?.img.close?.(); bg?.img.close?.(); frame = bg = req = null; }
  };
  $('.tp-v', o).addEventListener('click', () => setView(!view));

  // ---- 키보드: 폰 키보드로 친 글자를 PC로. 한글처럼 조합 중에 바뀐 글자는 지우고 다시 씀 ----
  // 입력칸 맨 앞에 안 보이는 글자를 하나 둬서, 비어 있을 때 지우기도 알 수 있게
  const kin = $('.tp-in', o), kbB = $('.tp-kb', o), ZW = '\u200b';
  let kLast = '';
  const kReset = () => { kin.value = ZW; kLast = ''; };
  const kSend = t => { for (let i = 0; i < t.length; i += 200) send('t,' + encodeURIComponent(t.slice(i, i + 200))); };
  kReset();
  kin.addEventListener('input', e => {
    let v = kin.value, gone = 0;
    if (v.startsWith(ZW)) v = v.slice(1); else { gone = 1; v = v.replaceAll(ZW, ''); }
    let i = 0; while (i < kLast.length && i < v.length && kLast[i] === v[i]) i++;
    const out = '\b'.repeat(kLast.length - i + gone) + v.slice(i);
    kLast = v;
    if (out) kSend(out);
    if (gone) kin.value = ZW + v;
    else if (!e.isComposing && v.length > 80 && v.endsWith(' ')) kReset();   // 길어지면 비움 (PC 쪽은 그대로)
  });
  kin.addEventListener('keydown', e => {
    if (e.key === 'Enter' && !e.isComposing) { e.preventDefault(); send('t,' + encodeURIComponent('\n')); kReset(); }
  });
  kbB.addEventListener('click', () => { if (document.activeElement === kin) kin.blur(); else kin.focus(); kbB.classList.toggle('on', document.activeElement === kin); });
  kin.addEventListener('focus', () => kbB.classList.add('on'));
  kin.addEventListener('blur', () => { kbB.classList.remove('on'); kReset(); });
  const watchdog = setInterval(() => want(), 1000);
  const ro = new ResizeObserver(() => { draw(); want(true); }); ro.observe(area);

  // ---- 손가락 처리 ----
  const pts = new Map();
  let G = null;            // 지금 동작 { max, t0, moved, mode: one|multi, drag, lp, tapDrag, lifted, cx, cy, hist, vel, kind, d0, dPrev }
  let lastTapUp = 0;
  const pairDist = () => { const a = [...pts.values()]; return a.length >= 2 ? Math.hypot(a[0].x - a[1].x, a[0].y - a[1].y) : 0; };
  area.addEventListener('pointerdown', e => {
    if (e.target.closest('.tp-top button')) return;
    e.preventDefault(); if (e.pointerType !== 'touch') area.setPointerCapture(e.pointerId);
    stopInertia(); touchBig();
    pts.set(e.pointerId, { x: e.clientX, y: e.clientY, d: 0 });
    if (!G) {
      G = { max: 1, t0: now(), moved: 0, mode: 'one', drag: false, lifted: false, cx: 0, cy: 0, hist: [], tapDrag: now() - lastTapUp < 280 };
      if (!G.tapDrag) G.lp = setTimeout(() => { if (G && G.mode === 'one' && G.moved < 8) { G.drag = true; send('d,l'); haptic(15); } }, 450);   // 타이머라 아이폰은 안 울림
      return;
    }
    if (G.lifted) return;                    // 두 손가락 이상 동작 중 손가락을 다시 댐: 같은 동작으로 이어감
    G.max = Math.max(G.max, pts.size);
    if (G.mode === 'one' && !G.drag && pts.size >= 2) {   // 두 번째 손가락 (늦게 닿아도): 여러 손가락 동작으로
      clearTimeout(G.lp); G.mode = 'multi'; G.tm = now(); G.d0 = G.dPrev = pairDist();
      if (G.tapDrag) G.tapDrag = false;
    } else if (G.mode === 'multi' && pts.size === 2) G.d0 = G.dPrev = pairDist();
  });
  area.addEventListener('pointermove', e => {
    const p = pts.get(e.pointerId); if (!p || !G) return;
    const dx = e.clientX - p.x, dy = e.clientY - p.y; p.x = e.clientX; p.y = e.clientY;
    if (!dx && !dy) return;
    const d = Math.hypot(dx, dy); p.d += d; G.moved = Math.max(G.moved, p.d);
    touchBig();
    if (G.mode === 'one') {
      if (G.moved >= 8) clearTimeout(G.lp);
      if (G.tapDrag && !G.drag && G.moved >= 8) { G.drag = true; send('d,l'); }   // 톡 하고 바로 끌기 = 드래그
      if (pts.size > 1) return;              // 드래그 중 다른 손가락은 커서를 안 움직임
      const a = P.sens * 1.25 * (1 + P.acc * Math.min(1.6, d / 14));   // 빠를수록 더 멀리 (천천히 = 정밀, 가속 P.acc)
      mx += dx * a; my += dy * a; later();
      return;
    }
    if (G.lifted) return;                    // 한 손가락이 먼저 떨어진 뒤: 남은 손가락은 무시
    const n = pts.size;
    G.cx += dx / n; G.cy += dy / n;
    const t = now(); G.hist.push([t, G.cx, G.cy]); while (G.hist.length > 2 && t - G.hist[0][0] > 100) G.hist.shift();
    if (G.max !== 2) return;                 // 세 · 네 손가락은 뗄 때 판정
    // 화면 보기: 벌리기 · 오므리기 = 확대 · 축소 (처음 움직임으로 스크롤과 구분)
    if (view && n === 2) {
      const dd = pairDist();
      if (!G.kind) { if (G.d0 > 0 && Math.abs(dd / G.d0 - 1) > 0.12) G.kind = 'pinch'; else if (Math.hypot(G.cx, G.cy) > 14) G.kind = 'pan'; }
      if (G.kind === 'pinch') { if (G.dPrev > 0) zoom = Math.max(1, Math.min(8, zoom * dd / G.dPrev)); G.dPrev = dd; redraw(); want(); return; }
      if (!G.kind) return;
    }
    scroll(dx / n, dy / n);
  });
  const up = e => {
    if (!pts.has(e.pointerId)) return;
    pts.delete(e.pointerId);
    if (!G) return;
    if (G.mode === 'multi' && !G.lifted) {   // 첫 손가락이 떨어짐: 이때까지 움직임으로 튕김 속도
      G.lifted = true;
      const h = G.hist, a = h[0], b = h[h.length - 1];
      G.vel = a && b && b[0] - a[0] > 8 && now() - b[0] < 80 ? { x: (b[1] - a[1]) / (b[0] - a[0]), y: (b[2] - a[2]) / (b[0] - a[0]) } : { x: 0, y: 0 };
      G.tl = now();
    }
    if (pts.size) return;
    const g = G; G = null; clearTimeout(g.lp);
    const dt = now() - g.t0;
    if (g.mode === 'one') {
      if (g.drag) send('u,l');
      else if (dt < 260 && g.moved < 8) { send('c,l'); haptic(); lastTapUp = now(); }   // 톡 (톡 뒤 또 톡 = 두 번 클릭)
      return;
    }
    const X = g.cx, Y = g.cy, dist = Math.hypot(X, Y), v = g.vel || { x: 0, y: 0 }, tapT = (g.tl || now()) - g.t0;
    const horiz = Math.abs(X) > Math.abs(Y) * 1.5;
    if (g.max === 2) {
      if (g.kind === 'pinch') return want(true);
      if (dist < 12 && tapT < 350) { haptic(); return send('c,r'); }
      if (horiz && Math.abs(v.x) > 0.8 && Math.abs(X) > 50 && tapT < 500) return send(X > 0 ? 'k,alt+left' : 'k,alt+right');   // 좌우 튕기기 = 뒤로 · 앞으로
      return startInertia(v.x, v.y);
    }
    if (g.max === 3) {
      if (dist < 30 && tapT < 400) { haptic(); return send('c,m'); }
      if (dist < 40) return;
      if (horiz) return send('k,alt+tab');
      return send(Y < 0 ? 'k,win+tab' : 'k,win+d');
    }
    // 네 손가락 이상
    if (dist < 40) return send('k,win+tab');
    if (horiz) return send(X < 0 ? 'k,ctrl+win+right' : 'k,ctrl+win+left');
    send(Y < 0 ? 'k,win+tab' : 'k,win+d');
  };
  area.addEventListener('pointerup', up);
  area.addEventListener('pointercancel', up);

  // ---- 내 버튼 줄: 처음과 끝이 있는 줄 — 폰을 눕히면 오른쪽에 세로로 (끌기 · 튕기면 관성, 끝에선 살짝 늘어났다 돌아옴, 살짝 톡 = 누르기). 맨 앞은 '설정' ----
  const wheel = $('.tp-wheel', o), track = $('.tp-track', o);
  let woff = 0, wspin = 0;
  const side = matchMedia('(orientation: landscape) and (max-height: 600px) and (min-width: 560px)');   // style.css와 같은 조건
  const at = e => side.matches ? e.clientY : e.clientX;
  const lo = () => Math.min(0, side.matches ? wheel.clientHeight - track.offsetHeight : wheel.clientWidth - track.offsetWidth);
  const fillWheel = () => {
    track.innerHTML = `<button class="key tp-set" data-tpset aria-label="설정">${svg('sliders', 2)}</button>` + mine.map(x => keyHTML(x, { preview: true }).replace('<button ', `<button data-tpk="${esc(x.id)}" `)).join('');
    woff = Math.max(lo(), Math.min(0, woff)); placeWheel();
  };
  const placeWheel = () => { track.style.transform = side.matches ? `translateY(${woff}px)` : `translateX(${woff}px)`; };
  {
    let wp = null;
    const stopSpin = () => { if (wspin) cancelAnimationFrame(wspin); wspin = 0; };
    wheel.addEventListener('pointerdown', e => {
      e.preventDefault(); if (e.pointerType !== 'touch') wheel.setPointerCapture(e.pointerId); stopSpin();
      wp = { id: e.pointerId, x: at(e), moved: 0, key: e.target.closest('[data-tpk], [data-tpset]'), hist: [[now(), at(e)]] };
    });
    wheel.addEventListener('pointermove', e => {
      if (!wp || e.pointerId !== wp.id) return;
      let dx = at(e) - wp.x; wp.x = at(e); wp.moved += Math.abs(dx);
      if (woff > 0 || woff < lo()) dx *= 0.35;   // 끝을 넘으면 뻑뻑하게
      woff += dx; placeWheel();
      const t = now(); wp.hist.push([t, at(e)]); while (wp.hist.length > 2 && t - wp.hist[0][0] > 100) wp.hist.shift();
    });
    const settle = v => {                      // 관성 + 끝에서 되돌아오기
      let t = now();
      const step = () => {
        const n = now(), dt = Math.min(40, n - t); t = n;
        const L = lo(), out = woff > 0 || woff < L;
        if (Math.abs(v) > 0.02) { woff += v * dt; v *= Math.pow(out ? 0.55 : 0.95, dt / 16); }
        else { v = 0; const tgt = woff > 0 ? 0 : woff < L ? L : woff; woff += (tgt - woff) * (1 - Math.pow(0.78, dt / 16)); if (Math.abs(tgt - woff) < 0.5) woff = tgt; }
        placeWheel();
        wspin = !closed && (v !== 0 || woff > 0 || woff < L) ? requestAnimationFrame(step) : 0;
      };
      wspin = requestAnimationFrame(step);
    };
    const wup = e => {
      if (!wp || e.pointerId !== wp.id) return;
      const p = wp; wp = null;
      if (p.moved < 8) {                     // 톡 = 그 버튼 누르기
        if (p.key?.hasAttribute('data-tpset')) { if (e.type === 'pointerup') { haptic(); togglePop(); } return settle(0); }
        const kk = p.key && mine.find(x => x.id === p.key.dataset.tpk);
        if (kk && e.type === 'pointerup') { haptic(); doPress(p.key, kk, 'press'); }
        return settle(0);
      }
      const a = p.hist[0], b = p.hist[p.hist.length - 1];
      const v = b[0] - a[0] > 8 && now() - b[0] < 80 ? (b[1] - a[1]) / (b[0] - a[0]) : 0;   // px/ms
      settle(Math.abs(v) < 0.1 ? 0 : v);
    };
    wheel.addEventListener('pointerup', wup); wheel.addEventListener('pointercancel', wup);
    fillWheel();
    new ResizeObserver(() => { woff = Math.max(lo(), Math.min(0, woff)); placeWheel(); }).observe(wheel);
  }

  // ---- 설정 (버튼 줄 맨 앞): 속도 · 가속 · 스크롤, 바꾸면 바로, 이 기기에 저장. 창 안 조작은 마우스를 안 움직임 ----
  let pop = null;
  const SETS = [['sens', '속도', 0.3, 3, 0.05], ['acc', '가속', 0, 2, 0.05], ['scr', '스크롤', 0.5, 6, 0.1]];
  const closePop = () => { pop?.remove(); pop = null; };
  const togglePop = () => {
    if (pop) return closePop();
    pop = document.createElement('div'); pop.className = 'tp-pop';
    pop.innerHTML = SETS.map(([id, n, mn, mx, st]) => `<label class="tp-row"><span>${n}</span><input type="range" data-k="${id}" min="${mn}" max="${mx}" step="${st}" value="${P[id]}"><output>${(+P[id]).toFixed(1)}</output></label>`).join('')
      + `<button class="btn tp-pick">${svg('grid', 2)}버튼 줄</button><button class="tp-pclose" aria-label="닫기">${padSvg('close')}</button>`;
    $('.tp-pick', pop).addEventListener('click', openPick);
    pop.addEventListener('input', e => {
      const r = e.target.closest('[data-k]'); if (!r) return;
      P[r.dataset.k] = +r.value; r.nextElementSibling.textContent = (+r.value).toFixed(1);
      localStorage.setItem('deck.pad', JSON.stringify(P));
    });
    $('.tp-pclose', pop).addEventListener('click', closePop);
    o.appendChild(pop);
  };
  // 버튼 줄 고르기: 위 = 보이는 버튼(순서대로), 아래 = 더할 수 있는 버튼. 누르면 옮겨감. 트랙패드 버튼에 저장 (모든 기기)
  const tile = x => keyHTML(x, { preview: true }).replace('<button ', `<button data-pk="${esc(x.id)}" `);
  const savePick = ids => {
    const kk = liveK(); kk.action ??= {};
    if (ids) kk.action.padKeys = ids; else delete kk.action.padKeys;
    push(); mine = pickMine(); fillWheel();
  };
  const openPick = () => {
    const paint = () => {
      const on = new Set(mine.map(x => x.id));
      pop.innerHTML = `<div class="tp-ph">보이기</div><div class="tp-pg">${mine.map(tile).join('') || '<span class="dim small">없음</span>'}</div>
        <div class="tp-ph">추가</div><div class="tp-pg">${pool.filter(x => !on.has(x.id)).map(tile).join('') || '<span class="dim small">없음</span>'}</div>
        <div class="tp-pf"><button class="btn tp-def">기본</button><button class="btn primary tp-ok">완료</button></div>`;
      pop.classList.add('pick');
    };
    pop.onclick = e => {
      const t = e.target.closest('[data-pk]');
      if (t) { e.stopPropagation(); const id = t.dataset.pk, ids = mine.map(x => x.id); savePick(ids.includes(id) ? ids.filter(x => x !== id) : [...ids, id]); return paint(); }
      if (e.target.closest('.tp-def')) { savePick(null); return paint(); }
      if (e.target.closest('.tp-ok')) closePop();
    };
    paint();
  };
  // 창 밖을 누르면 닫기만 (그 손가락은 트랙패드로 안 감)
  o.addEventListener('pointerdown', e => {
    if (!pop || pop.contains(e.target) || e.target.closest('[data-tpset]')) return;
    e.stopPropagation(); e.preventDefault(); closePop();
  }, true);

  o.addEventListener('contextmenu', e => e.preventDefault());
  // ---- 닫기: X 또는 폰 '뒤로' ----
  const shut = () => {
    if (closed) return;
    closed = true; stopInertia(); clearInterval(watchdog); ro.disconnect(); closePop();
    send('v'); send('r');
    if (G?.drag) send('u,l');
    try { ws?.close(); } catch (_) { }
    decReset(); frame?.img.close?.(); bg?.img.close?.();
    o.parentNode?.removeChild(o);
    removeEventListener('popstate', shut);
  };
  history.pushState({ tpad: 1 }, ''); addEventListener('popstate', shut);
  $('.tp-x', o).addEventListener('click', () => { if (history.state?.tpad) history.back(); else shut(); });
  setView(view);
  open();
}
// ---------------- 타이머: 시간 고르기 · 끝 알림 ----------------
const TIMER_PRESETS = [['1분', 60], ['3분', 180], ['5분', 300], ['10분', 600], ['15분', 900], ['30분', 1800], ['1시간', 3600]];
const timerName = k => String(k.label || '').replace('{timer}', '').trim() || '타이머';
const CHEV_UP = '<svg class="i" viewBox="0 0 24 24" width="18" height="18" stroke-width="2.2"><path d="M6 15l6-6 6 6"/></svg>';
const CHEV_DN = '<svg class="i" viewBox="0 0 24 24" width="18" height="18" stroke-width="2.2"><path d="M6 9l6 6 6-6"/></svg>';
function openTimerPick(el, k) {
  unlockAudio();
  let secs = Math.max(1, Math.min(86399, timerDefault(k)));
  const step = [3600, 60, 5], unit = ['시', '분', '초'];
  const o = sheet(`<div class="tpick"><div class="tp-head">${esc(timerName(k))}</div><div class="tp-big"></div>
    <div class="tp-cols">${unit.map((u, i) => `<div class="tp-col"><button class="tp-up" data-i="${i}" aria-label="${u} 올리기">${CHEV_UP}</button>
      <label><input type="number" inputmode="numeric" min="0" data-i="${i}"><span>${u}</span></label><button class="tp-dn" data-i="${i}" aria-label="${u} 내리기">${CHEV_DN}</button></div>`).join('')}</div>
    <div class="tp-chips">${TIMER_PRESETS.map(([n, s]) => `<button data-s="${s}">${n}</button>`).join('')}</div>
    <button class="tp-go">시작</button></div>`);
  o.classList.add('tpsheet');
  const ins = $$('.tp-cols input', o);
  const paint = () => { $('.tp-big', o).textContent = fmtTime(secs); const v = [Math.floor(secs / 3600), Math.floor(secs % 3600 / 60), secs % 60]; ins.forEach((x, i) => { if (document.activeElement !== x) x.value = v[i]; }); };
  const set = s => { secs = Math.max(1, Math.min(86399, s)); paint(); };
  const fromInputs = () => { const v = ins.map(x => Math.max(0, parseInt(x.value) || 0)); set(v[0] * 3600 + v[1] * 60 + v[2]); };
  ins.forEach(x => { x.addEventListener('input', fromInputs); x.addEventListener('blur', paint); x.addEventListener('focus', () => x.select()); });
  // 위·아래: 누르고 있으면 계속
  $$('.tp-up, .tp-dn', o).forEach(b => {
    const d = (b.classList.contains('tp-up') ? 1 : -1) * step[+b.dataset.i];
    let tm = null;
    const stop = () => { clearTimeout(tm); tm = null; };
    const go = first => { set(secs + d); tm = setTimeout(() => go(false), first ? 400 : 90); };
    b.addEventListener('pointerdown', e => { e.preventDefault(); go(true); });
    ['pointerup', 'pointerleave', 'pointercancel'].forEach(ev => b.addEventListener(ev, stop));
  });
  $$('.tp-chips button', o).forEach(b => b.onclick = () => set(+b.dataset.s));
  $('.tp-go', o).onclick = () => { fromInputs(); o.remove(); doPress(el, k, 'press', secs); };
  paint();
}

// 끝 알림: 폰·다른 기기에서 MyDeck이 열려 있으면 창 + 소리 (PC는 PC가 직접 울림)
let audioCtx = null;
function unlockAudio() {
  try { audioCtx ||= new (window.AudioContext || window.webkitAudioContext)(); if (audioCtx.state === 'suspended') audioCtx.resume(); } catch (_) { }
}
document.addEventListener('pointerdown', unlockAudio, { once: true, capture: true });
function beep() {
  if (!audioCtx) return;
  try {
    const t0 = audioCtx.currentTime;
    // 알람: 삐삐삐삐 네 번 (PC 알람과 같은 소리)
    for (let i = 0; i < 4; i++) {
      const s = t0 + i * 0.15;
      for (const [f, a] of [[2093, 0.5], [4186, 0.12]]) {
        const os = audioCtx.createOscillator(), g = audioCtx.createGain();
        os.type = 'sine'; os.frequency.value = f;
        g.gain.setValueAtTime(0.0001, s); g.gain.linearRampToValueAtTime(a, s + 0.006); g.gain.setValueAtTime(a, s + 0.079); g.gain.linearRampToValueAtTime(0.0001, s + 0.085);
        os.connect(g).connect(audioCtx.destination); os.start(s); os.stop(s + 0.09);
      }
    }
  } catch (_) { }
}
const seenDone = new Set();
function timerAlerts(st) {
  const tm = st.timer || {};
  // 다른 곳에서 확인했으면 창 닫기
  $$('.talert').forEach(x => { if (!tm[x.dataset.id]?.done) { clearInterval(x._ring); x.remove(); } });
  if (S.local) return;
  for (const [id, t] of Object.entries(tm)) {
    if (!t.done || seenDone.has(id + '|' + t.at)) continue;
    seenDone.add(id + '|' + t.at);
    if (Date.now() - t.at > 60000) continue;   // 오래전에 끝난 것 (새로 연 화면): 버튼 깜빡임만
    const o = document.createElement('div');
    o.className = 'talert'; o.dataset.id = id;
    o.innerHTML = `<div class="ta-box"><b>${esc(t.label || '타이머')} 끝</b><span>${fmtTime(t.total)}</span><button>확인</button></div>`;
    // 확인할 때까지 알람 반복 (최대 5분)
    let n = 0; beep(); o._ring = setInterval(() => { if (++n >= 125) clearInterval(o._ring); beep(); }, 2400);
    $('button', o).onclick = () => { clearInterval(o._ring); o.remove(); api('/api/press', { key: id, how: 'press', device: S.devId, folder: '' }).catch(() => { }); };
    document.body.appendChild(o);
  }
}
function flash(el, ok) {
  const k = $(`.key[data-id="${CSS.escape(el.dataset.id)}"]`) || el;
  k.classList.remove('ok', 'err'); void k.offsetWidth; k.classList.add(ok ? 'ok' : 'err');
}

// ---------------- 편집 화면 ----------------
const motionScroll = () => matchMedia('(prefers-reduced-motion: reduce)').matches ? 'instant' : 'smooth';
function showProperties() {
  if (!narrow()) return;
  requestAnimationFrame(() => {
    const ed = $('.ed'), panel = ed && $(ed.classList.contains('editing-key') ? '.insp' : '.lib', ed);
    if (!panel) return;
    ed.scrollBy({top: panel.getBoundingClientRect().top - ed.getBoundingClientRect().top - 8, behavior: motionScroll()});
  });
}
function saveStatus(label) {
  const el = $('.studio .save-status');
  if (!el) return;
  el.textContent = label; el.dataset.state = label;
  if (label === '저장됨') studioMotion(el, 0, 3);
}
function menuPoint(el) {
  const rect = el.getBoundingClientRect();
  return { clientX: rect.left, clientY: rect.bottom + 5 };
}
function studioMotion(el, x = 0, y = 0) {
  if (!el?.animate || matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  el.animate([{ opacity: .35, transform: `translate(${x}px,${y}px)` }, { opacity: 1, transform: 'none' }],
    { duration: 210, easing: 'cubic-bezier(.2,.8,.2,1)' });
}
function studioLayout() {
  if (narrow()) return '';
  if (innerHeight >= 880 && innerHeight >= innerWidth * .78 && dev().cols >= dev().rows * 1.45) return 'stacked';
  return innerWidth >= 1500 ? 'panoramic' : '';
}
function renderEditor() {
  const d = dev(), p = prof();
  if (S.sel !== null && !cells().some(c => c.pos === S.sel && !c.key?._pinned && !c.key?.id?.startsWith('__'))) S.sel = null;
  const narrowEd = narrow();
  const libOn = !narrowEd;
  S.edNarrow = narrowEd; S.studioLayout = studioLayout();
  const pick = (act, icon, title, value) => `<button class="studio-pick" data-act="${act}" aria-haspopup="true">
    ${svg(icon)}<span><small>${title}</small><b>${esc(value)}</b></span>${svg('arrow-down')}</button>`;
  $('#app').innerHTML = `<header class="top etop studio">
    <div class="wordmark"><i></i>MyDeck</div>
    ${pick('devdd', devIcon(d), '버튼판', d.name)}
    ${pick('profdd', 'layers', '프로필', p.name)}
    <span class="sp"></span>
    <span class="save-status" role="status">${S.dirty || S.pushing ? '저장 중' : '자동 저장'}</span>
    ${narrowEd ? '' : `<button class="btn" data-act="preview" aria-pressed="${!!S.preview}">${svg('eye')}<span>${S.preview ? '편집으로' : '미리 보기'}</span></button>`}
    ${useTabbar() ? '' : `<button class="btn" data-act="settings">${svg('sliders')}설정</button>`}
    ${S.editorMode || useTabbar() ? '' : '<button class="btn primary" data-act="done">완료</button>'}
  </header>
    <div class="offline" hidden>PC 연결 끊김 · 다시 연결 중…</div>
    <div class="ed ${libOn ? 'wlib' : ''} ${S.studioLayout}">
      <div class="canvas"><div class="crumbs"></div><div class="grid"></div><div class="pagebar"></div></div>
      <div class="insp"></div>
      <div class="lib"></div>
    </div>`;
  // 미리 보기: 편집 칸(빈 칸 +, 아래 설정, 오른쪽 목록)을 숨기고 버튼판만
  if (narrowEd) S.preview = false;
  document.body.classList.toggle('preview', !!S.preview);
  $('[data-act=preview]')?.addEventListener('click', e => {
    S.preview = !S.preview;
    const btn = e.currentTarget;
    btn.setAttribute('aria-pressed', String(S.preview));
    $('span', btn).textContent = S.preview ? '편집으로' : '미리 보기';
    document.body.classList.toggle('preview', S.preview);
    renderGrid();
    studioMotion($('.ed .grid'), 0, 6);
  });
  const menuAt = (btn, items) => { const r = btn.getBoundingClientRect(); ctxMenu({ clientX: r.left, clientY: r.bottom + 4 }, items); };
  $('[data-act=devdd]')?.addEventListener('click', e => devMenu(e.currentTarget));
  $('[data-act=profdd]')?.addEventListener('click', e => menuAt(e.currentTarget, [
    ...profsOf(S.devId).map(x => [x.name + (x.id === d.profile ? ' · 기본' : '') + (x.id === p.id ? '  ✓' : ''), () => { if (x.id === S.profId) return; S.profId = x.id; S.page = 0; S.folders = []; S.sel = null; S.pinned = false; render(); goProfile(x.id); }]),
    null, ['+ 새 프로필', addProfile], ['프로필 설정', openProfileSettings]]));
  $('[data-act=settings]')?.addEventListener('click', () => openSettings());
  $('[data-act=done]')?.addEventListener('click', () => { S.edit = false; S.sel = null; S.pinned = false; S.preview = false; document.body.classList.remove('preview'); render(); setTimeout(checkCode, 600); });
  // 페이지나 폴더가 바뀌어 편집 화면만 다시 그려도 하단 탐색을 유지한다.
  if (useTabbar()) { $('#app').insertAdjacentHTML('beforeend', tabbarHTML()); bindTabbar(); }
  renderGrid();
  bindEditorGrid($('.grid'));
  bindSwipe($('.canvas'));
  const lb = $('.ed .lib'); if (lb) drawLib(lb);
  watchDeckSize();
  drawInspector();
  loadLib();
}

/// 버튼판 목록 (누르면 그 버튼판으로, 연필 = 이름 고치기, 휴지통 = 가상 버튼판 삭제)
function devMenu(btn) {
  $('.ctx')?.remove();
  const m = document.createElement('div');
  m.className = 'ctx devmenu';
  const virts = S.cfg.devices.filter(x => x.kind === 'virtual').length;
  m.innerHTML = S.cfg.devices.map(x => `<div class="dmrow ${x.id === S.devId ? 'on' : ''}" data-did="${esc(x.id)}">
      <button class="dmname" data-go>${svg(devIcon(x))}<span>${esc(x.name)}</span></button>
      <button class="tool" data-ren title="이름 고치기">${svg('pencil')}</button>
      ${x.kind === 'virtual' && virts > 1 ? `<button class="tool" data-del title="삭제">${svg('trash')}</button>` : ''}</div>`).join('');
  document.body.appendChild(m);
  m.insertAdjacentHTML('beforeend', `<hr><button data-board-settings>버튼판 배치 설정</button><button data-board-new>+ PC 버튼판 추가</button>`);
  $('[data-board-settings]', m).onclick = () => { close(); openDeviceSettings(); };
  $('[data-board-new]', m).onclick = () => { close(); addVirtualDevice(); };
  const r = btn.getBoundingClientRect();
  m.style.left = Math.max(8, Math.min(r.left, innerWidth - m.offsetWidth - 8)) + 'px'; m.style.top = Math.min(r.bottom + 4, innerHeight - m.offsetHeight - 8) + 'px';
  const close = () => { m.remove(); removeEventListener('pointerdown', off, true); };
  const off = ev => { if (!m.contains(ev.target)) close(); };
  setTimeout(() => addEventListener('pointerdown', off, true), 0);
  $$('.dmrow', m).forEach(row => {
    const id = row.dataset.did, x = devById(id);
    $('[data-go]', row).onclick = () => { close(); if (id === S.devId) return; const peer = setBoards(prof()).find(b => b.device === id); S.devId = id; S.profId = peer?.id || S.state.active?.[S.devId] || dev().profile; S.page = 0; S.folders = []; S.sel = null; S.pinned = false; render(); };
    $('[data-ren]', row).onclick = () => {
      const nm = $('[data-go] span', row);
      nm.outerHTML = `<input class="inp dmin" value="${esc(x.name)}" spellcheck="false">`;
      const inp = $('.dmin', row); inp.focus(); inp.select();
      let done = false;
      const fin = ok => { if (done) return; done = true; const v = inp.value.trim(); close(); if (ok && v && v !== x.name) save(cfg => { const y = devById(id, cfg); if (y) y.name = v; }); };
      inp.onkeydown = ev => { if (ev.key === 'Enter') fin(true); if (ev.key === 'Escape') fin(false); };
      inp.onblur = () => fin(true);
      inp.onclick = ev => ev.stopPropagation();
    };
    $('[data-del]', row)?.addEventListener('click', async () => {
      close();
      if (!confirm(`'${x.name}' 버튼판을 삭제하시겠습니까?`)) return;
      if (await save(cfg => { cfg.devices = cfg.devices.filter(y => y.id !== id); cfg.profiles = cfg.profiles.filter(pp => pp.device !== id); }) && id === S.devId) {
        S.devId = S.cfg.devices.find(y => y.kind === 'virtual')?.id || S.cfg.devices[0].id; S.profId = dev().profile; S.page = 0; S.folders = []; render();
      }
    });
  });
}

function renderCrumbs() {
  const box = $('.crumbs');
  if (!box) return;
  const chain = folderChain();
  let h = S.pinned ? `<span class="cur">고정 키 (모든 페이지의 빈 칸에 표시)</span>` : `<button data-crumb="-1">${S.page + 1}페이지</button>`;
  if (!S.pinned) chain.forEach((k, i) => { h += `<span class="dim">›</span>` + (i === chain.length - 1 ? `<span class="cur">${esc(k.label || '폴더')}${k.auto ? ' (자동)' : ''}</span>` : `<button data-crumb="${i}">${esc(k.label || '폴더')}</button>`); });
  if (S.subPages > 1) h += `<span class="sp"></span><span class="dim">${S.sub + 1} / ${S.subPages} · 옆으로 넘기기</span>`;
  if (!S.pinned && !chain.length) {
    h = `<button class="page-tools" data-page-tools title="페이지 관리" aria-haspopup="menu">${S.page+1}페이지 ${svg('arrow-down')}</button>
      <div class="bg-tools">
        <button data-bg-file title="배경 이미지 선택">${svg('image')}배경</button>
        ${pageBg() ? '<button data-bg-fit title="배경 위치와 크기 조절">위치·크기</button>' : ''}
        ${prof().pages.length > 1 ? `<label title="모든 페이지에 같은 배경 사용"><input type="checkbox" data-bg-share ${bgOne() ? 'checked' : ''}>배경 공유</label>` : ''}
      </div>`;
  }
  h += `<button class="layout-link" data-layout title="버튼판 배치">${svg('grid')}배치 ${dev().cols} × ${dev().rows}</button>`;
  if (S.placing) h = `<span class="placing">${svg('arrow-down')}놓을 빈 칸 선택</span><span class="sp"></span><button data-noplace>취소</button>`;
  box.innerHTML = h;
  $('[data-layout]', box)?.addEventListener('click', openDeviceSettings);
  $('[data-bg-file]', box)?.addEventListener('click', () => chooseBackground(S.page));
  $('[data-bg-fit]', box)?.addEventListener('click', () => adjustBackground(S.page));
  $('[data-bg-share]', box)?.addEventListener('change', e => edit(cfg => setBgMode(prof(cfg), e.target.checked, S.page), { inspector:false }));
  $('[data-page-tools]', box)?.addEventListener('click', e => pageMenu(menuPoint(e.currentTarget), S.page));
  $('[data-noplace]', box)?.addEventListener('click', () => { S.placing = null; renderCrumbs(); });
  $$('[data-crumb]', box).forEach(b => b.onclick = () => { S.folders = S.folders.slice(0, +b.dataset.crumb + 1); S.sel = null; S.sub = 0; renderEditor(); });
  const pb = $('[data-crumb="-1"]', box);
  if (pb) pb.oncontextmenu = e => { e.preventDefault(); pageMenu(e, S.page); };
}

function renderPageBar() {
  const bar = $('.pagebar');
  if (!bar) return;
  const p = prof();
  bar.innerHTML = `<div class="pbmid">` + p.pages.map((_, i) => `<button class="pg ${!S.pinned && i === S.page ? 'on' : ''}" data-pg="${i}" aria-label="${i+1}페이지">${i+1}</button>`).join('')
    + (p.pages.length < 10 ? '<button class="pg add" data-pgadd aria-label="페이지 추가" title="페이지 추가">+</button>' : '')
    + `<button class="pg pin ${S.pinned ? 'on' : ''}" data-pgpin title="모든 페이지의 빈 칸에 표시">고정 키</button></div>`;
  if (!S.pinned && !inFolder() && p.pages.length < 10) {
    $('.pbmid', bar).insertAdjacentHTML('beforeend', `<button class="pg duplicate" data-duplicate title="현재 페이지 복제" aria-label="현재 페이지 복제">${svg('copy')}</button>`);
    $('[data-duplicate]', bar).onclick = () => duplicatePage(S.page);
  }
  $$('[data-pg]', bar).forEach(b => {
    b.onclick = () => {
      const dir = Math.sign(+b.dataset.pg - S.page);
      S.page = +b.dataset.pg; S.folders = []; S.pinned = false; S.sel = null; renderEditor();
      if (dir) studioMotion($('.ed .grid'), dir * 18);
    };
    b.oncontextmenu = e => { e.preventDefault(); pageMenu(e, +b.dataset.pg); };
    b.draggable = p.pages.length > 1 && !document.body.classList.contains('touch');
    b.ondragstart = e => e.dataTransfer.setData('application/x-mydeck-page', b.dataset.pg);
    b.ondragover = e => {
      if ([...e.dataTransfer.types].some(t => t === 'Files' || t === 'application/x-mydeck-page')) {
        e.preventDefault(); b.classList.add('over');
      }
    };
    b.ondragleave = () => b.classList.remove('over');
    b.ondrop = e => {
      b.classList.remove('over'); e.preventDefault();
      const from = e.dataTransfer.getData('application/x-mydeck-page');
      if (from !== '') return movePage(+from, +b.dataset.pg);
      const f = imgFile(e.dataTransfer); if (f) setPageBg(+b.dataset.pg, f);
    };
  });
  $('[data-pgadd]', bar)?.addEventListener('click', addPage);
  $('[data-pgpin]', bar).onclick = () => { S.pinned = !S.pinned; S.folders = []; S.sel = null; renderEditor(); };
}

function addPage() {
  edit(cfg => {
    const p = prof(cfg);
    if (p.pages.length >= 10) return;
    // 페이지는 옆으로 넘기기·아래 점으로 이동 (이전/다음 키는 따로 안 만듦)
    p.pages.push({ id: 'pg' + newId(), keys: {}, background: '' });
    S.page = p.pages.length - 1; S.folders = []; S.pinned = false; S.sel = null;
  }, { inspector: false });
  renderEditor();
}
const navKey = to => ({ id: newId(), label: to === 'next' ? '다음' : '이전', icon: to === 'next' ? 'arrow-right' : 'arrow-left', image: '', color: '#1f1f1f', action: { type: 'nav', to } });
function firstFreeIn(c, start = 0) { const used = new Set(keyEntries(c).map(x => x[0])); let i = start; while (used.has(i)) i++; return i; }

/// 페이지 배경: 파일을 크게(2560px까지) 올려서 그 페이지 배경으로
async function setPageBg(i, file) {
  try {
    const r = await api('/api/icon', { data: await shrinkImage(file, 2560, 'image/jpeg'), max: 2560 });
    let unhid = false;
    edit(cfg => {
      const p = prof(cfg), d = devById(S.devId, cfg);
      if (bgOne(p)) p.background = r.url; else p.pages[i].background = r.url;
      if (d?.op?.bg === 0) { d.op.bg = 100; unhid = true; }
    }, { inspector: false });
    toast(unhid ? '배경 적용됨 (배경 불투명도 100%)' : '배경 적용됨');
  } catch (err) { toast(err.message, true); }
}
const chooseBackground = i => pickFile('image/*', f => setPageBg(i, f));
function adjustBackground(i) {
  if (!bgOne()) S.page = i;
  S.bgAdj = true; renderGrid();
  studioMotion($('.bga-bar input'), 0, 5);
}
const bgItems = i => [
  ['배경 이미지…', () => chooseBackground(i)],
  ['배경 위치·크기', () => adjustBackground(i), bgOne() ? !prof().background : !prof().pages[i]?.background],
  ['배경 빼기', () => edit(cfg => { const p = prof(cfg); if (bgOne(p)) p.background = ''; else p.pages[i].background = ''; }, { inspector: false }),
    bgOne() ? !prof().background : !prof().pages[i]?.background],
  [(bgOne() ? '✓ ' : '') + '모든 페이지 같은 배경', () => edit(cfg => { const p = prof(cfg); setBgMode(p, !bgOne(p), i); }, { inspector: false })],
];
/// 배경: 모든 페이지 같은 배경(one) ↔ 페이지마다(page). 같은 배경으로 바꿀 때 비어 있으면 i번 페이지(없으면 처음 있는 것) 배경으로
function setBgMode(p, one, i) {
  p.bgMode = one ? 'one' : 'page';
  if (one && !p.background) p.background = p.pages[i]?.background || p.pages.find(x => x.background)?.background || '';
}
const bgHere = () => !S.pinned && (bgOne() || !inFolder());
const imgFile = dt => [...(dt?.files || [])].find(f => f.type.startsWith('image/'));

function changePageOrder(i, to, copy) {
  const pages = prof().pages;
  if (!Number.isInteger(i) || !pages[i] || (copy ? pages.length >= 10 : !pages[to] || i === to)) return;
  S.sel = null; S.pinned = false; S.folders = []; S.sub = 0; S.bgAdj = false;
  edit(cfg => {
    const list = prof(cfg).pages;
    const page = copy ? reId(clone(list[i])) : list.splice(i, 1)[0];
    if (copy) page.id = 'pg' + newId();
    list.splice(to, 0, page); S.page = to;
  });
  studioMotion($('.ed .pg.on'), Math.sign(i - to) * 14);
}
const duplicatePage = i => changePageOrder(i, i + 1, true);
const movePage = (i, to) => changePageOrder(i, to, false);
function pageMenu(e, i) {
  const p = prof();
  const direct = i === S.page && !inFolder() && !S.pinned;
  const bg = bgItems(i);
  ctxMenu(e, [
    ...(direct ? (pageBg() ? [bg[2]] : []) : [...bg, null]),
    ...(!direct ? [['페이지 복제', () => duplicatePage(i), p.pages.length >= 10]] : []),
    ...(i > 0 ? [['왼쪽으로', () => movePage(i, i-1)]] : []),
    ...(i < p.pages.length-1 ? [['오른쪽으로', () => movePage(i, i+1)]] : []),
    ...(p.pages.length > 1 ? [null] : []),
    ['페이지 삭제', () => { if (!confirm(`${i + 1}페이지와 안의 키를 삭제하시겠습니까?`)) return; S.sel = null; S.folders = []; S.sub = 0; S.pinned = false; edit(cfg => { const pp = prof(cfg); pp.pages.splice(i, 1); if (!pp.pages.length) pp.pages.push({ id: 'pg' + newId(), keys: {} }); S.page = Math.max(0, i - 1); }, { inspector: false }); renderEditor(); }],
  ]);
}

/// 키와 안쪽 키에 새 id
function reId(x) { if (x.id) x.id = newId(); for (const k of Object.values(x.keys || {})) reId(k); return x; }

function bindEditorGrid(grid) {
  // 집어 올린 뒤에만 브라우저의 세로 스크롤보다 버튼 이동을 우선한다.
  grid.addEventListener('touchmove', e => {
    if (e.cancelable && (S.carrying || e.target.closest('.picked'))) e.preventDefault();
  }, { passive: false });
  // 꾹 누르면(터치 0.35초 · 마우스 0.28초) 집어 올림 → 그다음 움직이면 옮기기. 그 전에 움직이면 안 옮겨짐 (실수로 옮겨지던 것)
  // 터치로 집어 올린 채 가만히 있으면 메뉴 (복사 · 삭제 등)
  grid.addEventListener('pointerdown', e => {
    const touch = e.pointerType === 'touch';
    if ((!touch && e.button !== 0) || S.placing || S.bgAdj) return;
    const el = e.target.closest('[data-pos]');
    if (!el || +el.dataset.pos < 0) return;
    const canMove = el.matches('.key[data-id]') && movable(keyAt(+el.dataset.pos));
    const x0 = e.clientX, y0 = e.clientY;
    let lifted = false;
    const gesture = pressGesture;
    const liftT = canMove ? setTimeout(() => { if (gesture?.moved) return; lifted = true; liveKey(el).classList.add('picked'); navigator.vibrate?.(12); }, touch ? 350 : 280) : 0;
    const menuT = touch ? setTimeout(() => { done(); unpick(); if (gesture?.moved) return; suppressUntil = Date.now() + 600; navigator.vibrate?.(15); keyMenu({ clientX: x0, clientY: y0 }, +el.dataset.pos); }, 700) : 0;
    const mv = ev => {
      if (Math.hypot(ev.clientX - x0, ev.clientY - y0) <= (lifted ? 4 : 8)) return;
      done();
      if (lifted) { unpick(); startKeyDrag(el, x0, y0); }
    };
    const unpick = () => $$('.key.picked', grid).forEach(n => n.classList.remove('picked'));
    const up = () => { done(); unpick(); };
    const done = () => { clearTimeout(liftT); clearTimeout(menuT); removeEventListener('pointermove', mv); removeEventListener('pointerup', up); removeEventListener('pointercancel', up); };
    addEventListener('pointermove', mv); addEventListener('pointerup', up); addEventListener('pointercancel', up);
  });
  grid.addEventListener('click', e => {
    if (Date.now() < suppressUntil) return;
    const nav = e.target.closest('[data-nav]');
    if (nav) { if (nav.dataset.nav === 'back') { S.folders.pop(); S.sub = 0; S.sel = null; return renderEditor(); } return flipSub(nav.dataset.nav === 'next' ? 1 : -1); }
    const el = e.target.closest('[data-pos]');
    if (!el) return;
    const pos = +el.dataset.pos;
    const k = keyAt(pos);
    // 서랍 버튼 놓을 칸 고르는 중 (폰)
    if (S.placing) {
      if (pos < 0 || k) return toast('빈 칸 선택', true);
      const id = S.placing; S.placing = null;
      placeDrawer(id, pos); renderCrumbs();
      return;
    }
    if (k?._pinned) { toast('고정 키 (아래 "고정"에서 수정)'); return; }
    if (k?.id?.startsWith('__')) { toast('자동 생성 키'); return; }
    const same = S.sel === pos;
    S.sel = pos;
    // 칸을 다시 그리지 않고 선택 표시만 바꿈 (두 번 클릭이 같은 칸에 닿게)
    $$('.selk', grid).forEach(n => n.classList.remove('selk'));
    el.classList.add('selk');
    const inspector = $('.ed .insp');
    if (!same) {
      inspector._effectsReturn = null;
      S.logicTab = 'press'; S.stateTab = 1; drawInspector();
    } else if (inspector._effectsReturn) resumeKeyEditor(inspector);
    if (narrow()) showProperties();
    else if (!k) studioMotion($('.lib .search'), 0, 5);
  });
  grid.addEventListener('dblclick', e => {
    const el = (e.target.closest('.key[data-id]') ? e.target : document.elementFromPoint(e.clientX, e.clientY))?.closest('.key[data-id]');
    const k = el && keyAt(+el.dataset.pos);
    if (k && isFolderKey(k) && !k._pinned) { S.folders.push(k.id); S.sel = null; S.sub = 0; renderEditor(); }
  });
  grid.addEventListener('contextmenu', e => {
    e.preventDefault();
    if (Date.now() < suppressUntil) return;   // 터치 길게 누르기에서 이미 메뉴 띄움
    const el = e.target.closest('[data-pos]');
    if (!el || +el.dataset.pos < 0) { if (bgHere()) pageMenu(e, S.page); return; }
    keyMenu(e, +el.dataset.pos);
  });
  // 끌어다 놓기: 키 옮기기 / 동작 목록에서 놓기 / 이미지 파일
  grid.addEventListener('dragstart', e => {
    const el = e.target.closest('.key[data-id]');
    if (!el) return;
    e.dataTransfer.setData('text/plain', 'key:' + el.dataset.pos);
    el.classList.add('dragging'); dragging = true;
  });
  grid.addEventListener('dragend', () => { dragging = false; grid.classList.remove('bgover'); $$('.dragging,.over').forEach(n => n.classList.remove('dragging', 'over')); });
  grid.addEventListener('dragleave', e => { if (!grid.contains(e.relatedTarget)) grid.classList.remove('bgover'); });
  grid.addEventListener('dragover', e => {
    const el = e.target.closest('[data-pos]');
    if (!el || +el.dataset.pos < 0) {
      // 칸 사이(빈 바탕)에 이미지 파일 → 페이지 배경
      if (bgHere() && [...(e.dataTransfer?.types || [])].includes('Files')) { e.preventDefault(); $$('.over').forEach(n => n.classList.remove('over')); grid.classList.add('bgover'); }
      return;
    }
    grid.classList.remove('bgover');
    if (![...(e.dataTransfer?.types || [])].includes('text/plain') && !keyAt(+el.dataset.pos)) {
      $$('.over').forEach(n => n.classList.remove('over'));
      return;
    }
    e.preventDefault();
    $$('.over').forEach(n => n.classList.remove('over'));
    el.classList.add('over');
  });
  grid.addEventListener('drop', async e => {
    const el = e.target.closest('[data-pos]');
    $$('.over').forEach(n => n.classList.remove('over'));
    grid.classList.remove('bgover');
    if (!el || +el.dataset.pos < 0) {
      const f = bgHere() && imgFile(e.dataTransfer);
      if (f) { e.preventDefault(); setPageBg(S.page, f); }
      return;
    }
    e.preventDefault();
    const to = +el.dataset.pos;
    const data = e.dataTransfer.getData('text/plain');
    if (data.startsWith('key:')) return moveKey(+data.slice(4), to);
    if (data.startsWith('lib:')) return placeLib(data.slice(4), to);
    if (data.startsWith('drawer:')) {
      if (contOf().keys?.[to] && !confirm('이 칸의 버튼을 바꾸시겠습니까?')) return;
      return placeDrawer(data.slice(7), to);
    }
    if (!keyAt(to)) { toast('기능이 없는 빈 칸에는 이미지를 넣을 수 없습니다', true); return; }
    // 이미지 (파일·웹페이지 그림): 그 칸 버튼의 이미지로
    try { const url = await imageFromTransfer(e.dataTransfer); if (url) imageToSlot(to, url); }
    catch (err) { toast(err.message, true); }
  });
}

function moveKey(from, to) {
  if (from === to) return;
  edit(cfg => {
    const c = contOf(cfg);
    const a = c.keys[from], b = c.keys[to];
    if (!a) return;
    c.keys[to] = a;
    if (b) c.keys[from] = b; else delete c.keys[from];
  }, { inspector: false });
  S.sel = to; drawInspector();
}

/// 칸에 이미지 넣기 (파일이나 이미 올린 주소). 처음 넣는 이미지는 불투명도 40%
async function imageToSlot(pos, fileOrUrl) {
  try {
    if (!keyAt(pos)) { toast('기능이 없는 빈 칸에는 이미지를 넣을 수 없습니다', true); return; }
    const url = typeof fileOrUrl === 'string' ? fileOrUrl : (await api('/api/icon', { data: await shrinkImage(fileOrUrl) })).url;
    edit(cfg => {
      const c = contOf(cfg), k = c.keys[pos];
      if (!k) return;
      swapPic(k, url); k.image = url; k.imageOpacity ??= 100; k.imageFit ??= cfg.settings.imageFit || 'cover'; propagate(cfg, k);
    });
    S.sel = pos; drawInspector();
  } catch (err) { toast(err.message, true); }
}

function delKeyAt(pos) {
  const k = keyAt(pos);
  if (!k || k._pinned || k.id?.startsWith('__')) return;
  if (isFolderKey(k) && Object.keys(k.keys || {}).length && !confirm(`'${k.label || '폴더'}' 폴더와 안의 키를 모두 삭제하시겠습니까?`)) return;
  edit(cfg => delete contOf(cfg).keys[pos], { inspector: false }); drawInspector();
}
function keyMenu(e, pos) {
  const k = keyAt(pos);
  if (k?._pinned || k?.id?.startsWith('__')) return;
  const set = f => edit(cfg => f(contOf(cfg)), { inspector: false });
  const items = k ? [
    ['복사', () => { S.clip = clone(k); toast('복사됨'); }],
    ['잘라내기', () => { S.clip = clone(k); set(c => delete c.keys[pos]); if (S.sel === pos) drawInspector(); }],
    ['붙여넣기 (덮어쓰기)', () => { const c2 = reId(clone(S.clip)); set(c => c.keys[pos] = c2); drawInspector(); }, !S.clip],
    ['복제', () => { const c2 = reId(clone(k)); set(c => c.keys[firstFreeIn(c, inFolder() ? 1 : 0)] = c2); }],
    ['내가 만든 버튼에 넣기', () => keyToDrawer(pos), !!(k.src && drawerItem(k.src))],
    null,
    ['이미지 바꾸기…', () => pickFile('image/*', f => imageToSlot(pos, f))],
    ['폴더 열기', () => { S.folders.push(k.id); S.sel = null; renderEditor(); }, !isFolderKey(k)],
    ['내보내기', () => exportKey(k)],
    null,
    ['삭제', () => delKeyAt(pos)],
  ] : [
    ['폴더 만들기', () => { set(c => c.keys[pos] = { id: newId(), label: '폴더', icon: 'folder', image: '', color: '#262626', action: { type: 'folder' }, keys: {} }); S.sel = pos; drawInspector(); }],
    ['멀티 액션', () => { set(c => c.keys[pos] = { id: newId(), label: '멀티 액션', icon: 'layers', image: '', color: '#262626', action: { type: 'macro', steps: [] } }); S.sel = pos; drawInspector(); }],
    ['Key Logic (누르기·두 번·길게)', () => { set(c => c.keys[pos] = { id: newId(), label: '', icon: 'grid', image: '', color: '#262626', action: { type: 'none' }, logic: { double: { type: 'none' }, hold: { type: 'none' } } }); S.sel = pos; S.logicTab = 'press'; drawInspector(); }],
    ['붙여넣기', () => { const c2 = reId(clone(S.clip)); set(c => c.keys[pos] = c2); S.sel = pos; drawInspector(); }, !S.clip],
    ['파일에서 가져오기…', () => pickFile('.json,application/json', f => importKeyFile(f, pos))],
  ];
  if (bgHere()) items.push(null, ...bgItems(S.page));
  ctxMenu(e, items);
}

function ctxMenu(e, items) {
  $('.ctx')?.remove();
  const m = document.createElement('div');
  m.className = 'ctx';
  m.innerHTML = items.map((it, i) => it ? `<button data-i="${i}" ${it[2] ? 'disabled' : ''}>${esc(it[0])}</button>` : '<hr>').join('');
  document.body.appendChild(m);
  const x = Math.min(e.clientX, innerWidth - m.offsetWidth - 8), y = Math.min(e.clientY, innerHeight - m.offsetHeight - 8);
  m.style.left = Math.max(8, x) + 'px'; m.style.top = Math.max(8, y) + 'px';
  m.addEventListener('click', ev => { const b = ev.target.closest('button[data-i]'); if (!b) return; m.remove(); items[+b.dataset.i][1](); });
  setTimeout(() => addEventListener('pointerdown', function off(ev) { if (!m.contains(ev.target)) { m.remove(); removeEventListener('pointerdown', off, true); } }, true), 0);
}

function pickFile(accept, cb) {
  const i = document.createElement('input');
  i.type = 'file'; i.accept = accept;
  i.onchange = () => { if (i.files[0]) cb(i.files[0]); };
  i.click();
}

// ---------------- 동작 목록 (오른쪽) ----------------
async function loadLib() {
  if (S.lib) return;
  S.lib = { out: [], in: [], mons: [], rgb: { available: false, profiles: [] }, info: {} };
  const [ad, mo, rg, inf] = await Promise.allSettled([api('/api/audio-devices'), api('/api/monitors'), api('/api/rgb'), api('/api/info')]);
  if (ad.status === 'fulfilled') { S.lib.out = ad.value.output || []; S.lib.in = ad.value.input || []; }
  if (mo.status === 'fulfilled') S.lib.mons = mo.value.monitors || [];
  if (rg.status === 'fulfilled') S.lib.rgb = rg.value;
  if (inf.status === 'fulfilled') S.lib.info = inf.value;
  redrawLib();
  if (S.sel !== null && !$('.insp :focus')) drawInspector(true);
}

/// 목록: [분류, [{id, name, sub, icon, color, make()}]]
function libGroups() {
  const L = S.lib || { out: [], in: [], mons: [], rgb: {}, info: {} };
  const K = (label, icon, action, extra = {}) => ({ label, icon, action, ...extra });
  const g = [];
  g.push(['시스템', [
    { name: '프로그램 열기', sub: '앱이나 파일을 실행합니다', icon: 'window', make: () => K('', 'window', { type: 'program', path: '', args: '', hold: 'none', showRunning: true }) },
    { name: '프로그램 닫기', icon: 'close', make: () => K('닫기', 'close', { type: 'close', process: '' }) },
    { name: '웹사이트', icon: 'globe', make: () => K('', 'globe', { type: 'url', url: '' }) },
    { name: '단축키', sub: '키 조합을 한 번에 입력합니다', icon: 'keyboard', make: () => K('', 'keyboard', { type: 'hotkey', keys: '' }) },
    { name: '단축키 전환', sub: '누를 때마다 두 단축키를 번갈아', icon: 'repeat', make: () => K('', 'keyboard', { type: 'hotkey', keys: '' }, { state: { source: 'toggle', color: '#2c4f7c', icon: '', label: '', action: { type: 'hotkey', keys: '' } } }) },
    { name: '텍스트', icon: 'text', make: () => K('', 'text', { type: 'text', text: '', mode: 'type' }) },
    { name: '트랙패드', sub: '폰 · 태블릿', icon: 'mouse', make: () => K('트랙패드', 'mouse', { type: 'trackpad', sens: '1' }) },
    { name: '멀티미디어', icon: 'play', make: () => K('', 'play', { type: 'media', what: 'playpause' }) },
    { name: '명령 실행', icon: 'terminal', make: () => K('', 'terminal', { type: 'command', command: '', wait: true }) },
    { name: 'PC 잠금', icon: 'lock', make: () => K('잠금', 'lock', { type: 'system', what: 'lock' }) },
    { name: '모니터 끄기', icon: 'monitor-off', make: () => K('모니터 끄기', 'monitor-off', { type: 'system', what: 'monitorOff' }) },
  ]]);
  // 자주 쓰는 사이트: 색은 그 서비스 색
  const site = (name, url, icon, color) => ({ name, icon, color, make: () => K(name, icon, { type: 'url', url }, { color }) });
  g.push(['사이트', [
    site('YouTube', 'https://www.youtube.com', 'play', '#e62117'),
    site('치지직', 'https://chzzk.naver.com', 'live', '#00a86b'),
    site('SOOP', 'https://www.sooplive.co.kr', 'live', '#1f5bff'),
    site('Twitch', 'https://www.twitch.tv', 'live', '#9146ff'),
    site('Instagram', 'https://www.instagram.com', 'camera', '#d62976'),
    site('X', 'https://x.com', 'chat', '#3a3a3a'),
    site('Discord', 'https://discord.com/app', 'headset', '#5865f2'),
    site('Netflix', 'https://www.netflix.com', 'film', '#c40812'),
    site('Spotify', 'https://open.spotify.com', 'music', '#1db954'),
    site('Gmail', 'https://mail.google.com', 'mail', '#d93025'),
    site('네이버', 'https://www.naver.com', 'search', '#03a94d'),
    site('Google', 'https://www.google.com', 'search', '#3b78e7'),
    site('ChatGPT', 'https://chatgpt.com', 'chat', '#10a37f'),
    site('Claude', 'https://claude.ai', 'star', '#d97757'),
    site('파파고', 'https://papago.naver.com', 'globe', '#1e9e5a'),
    site('날씨', 'https://weather.naver.com', 'cloud', '#3f86d9'),
  ]]);
  // 프로그램·폴더·설정 바로 열기 (폴더는 shell: 이름이라 OneDrive로 옮겨져 있어도 열림)
  const open = (name, icon, path, args = '') => ({ name, icon, make: () => K(name, icon, { type: 'program', path, args, hold: 'none', showRunning: false }) });
  const folder = (name, icon, shell) => open(name, icon, 'explorer.exe', `"shell:${shell}"`);
  const setting = (name, icon, page) => ({ name, icon, make: () => K(name, icon, { type: 'command', command: `start "" ms-settings:${page}`, wait: false }) });
  g.push(['바로 열기', [
    open('계산기', 'grid', 'calc.exe'),
    open('메모장', 'pencil', 'notepad.exe'),
    open('그림판', 'image', 'mspaint.exe'),
    open('터미널', 'terminal', 'wt.exe'),
    folder('다운로드', 'download', 'Downloads'),
    folder('문서', 'folder', 'Personal'),
    folder('사진', 'image', 'My Pictures'),
    folder('스크린샷', 'camera', 'Screenshots'),
    folder('휴지통', 'trash', 'RecycleBinFolder'),
    setting('소리 설정', 'volume', 'sound'),
    setting('디스플레이 설정', 'monitor', 'display'),
    setting('블루투스 설정', 'bluetooth', 'bluetooth'),
    open('사운드 장치', 'speaker', 'control.exe', 'mmsys.cpl'),
  ]]);
  // 윈도우 단축키: 아래 작은 글씨가 실제 키
  const kname = s => s.split('+').map(x => ({ win: 'Win', ctrl: 'Ctrl', shift: 'Shift', alt: 'Alt', esc: 'Esc', left: '←', right: '→', up: '↑', down: '↓', period: '.', printscreen: 'PrtSc' }[x] || x.toUpperCase())).join(' + ');
  const hk = (name, keys, icon, label = name) => ({ name, sub: kname(keys), icon, make: () => K(label, icon, { type: 'hotkey', keys }) });
  g.push(['창·화면', [
    hk('창 왼쪽 반', 'win+left', 'arrow-left', '왼쪽 반'),
    hk('창 오른쪽 반', 'win+right', 'arrow-right', '오른쪽 반'),
    hk('창 최대화', 'win+up', 'window', '최대화'),
    hk('모든 창 최소화', 'win+m', 'minus', '모두 최소화'),
    hk('바탕화면 보기', 'win+d', 'home', '바탕화면'),
    hk('창 바꾸기', 'alt+tab', 'shuffle'),
    hk('창 닫기', 'alt+f4', 'close'),
    hk('다음 가상 데스크톱', 'ctrl+win+right', 'arrow-right', '다음 데스크톱'),
    hk('이전 가상 데스크톱', 'ctrl+win+left', 'arrow-left', '이전 데스크톱'),
    hk('화면 캡처 (영역)', 'win+shift+s', 'scissors', '캡처'),
    hk('화면 녹화', 'win+alt+r', 'record', '녹화'),
    hk('클립보드 기록', 'win+v', 'copy', '클립보드'),
    hk('이모지', 'win+period', 'smile'),
    hk('HDR 켜기/끄기', 'win+alt+b', 'sun', 'HDR'),
    hk('화면 전환 (프로젝터)', 'win+p', 'cast', '화면 전환'),
    hk('작업 관리자', 'ctrl+shift+esc', 'cpu'),
    hk('설정', 'win+i', 'sliders'),
    hk('파일 탐색기', 'win+e', 'folder', '탐색기'),
    hk('실행', 'win+r', 'terminal'),
    hk('Xbox Game Bar', 'win+g', 'gamepad', 'Game Bar'),
  ]]);
  g.push(['편집·브라우저', [
    hk('복사', 'ctrl+c', 'copy'),
    hk('붙여넣기', 'ctrl+v', 'copy'),
    hk('잘라내기', 'ctrl+x', 'scissors'),
    hk('되돌리기', 'ctrl+z', 'arrow-left'),
    hk('다시 실행', 'ctrl+y', 'arrow-right'),
    hk('모두 선택', 'ctrl+a', 'check'),
    hk('저장', 'ctrl+s', 'save'),
    hk('찾기', 'ctrl+f', 'search'),
    hk('새 탭', 'ctrl+t', 'plus'),
    hk('탭 닫기', 'ctrl+w', 'close'),
    hk('닫은 탭 다시 열기', 'ctrl+shift+t', 'refresh', '탭 복구'),
    hk('새로 고침', 'f5', 'refresh'),
    hk('시크릿 창', 'ctrl+shift+n', 'eye-off', '시크릿'),
    hk('확대', 'ctrl+plus', 'plus'),
    hk('축소', 'ctrl+minus', 'minus'),
  ]]);
  // 회의·통화: 그 프로그램이 앞에 있을 때 동작 (디스코드는 전역 단축키로 정해 두면 언제나)
  g.push(['회의·통화', [
    hk('디스코드 마이크', 'ctrl+shift+m', 'mic', '마이크'),
    hk('디스코드 헤드셋', 'ctrl+shift+d', 'headset', '헤드셋'),
    hk('Zoom 마이크', 'alt+a', 'mic', '마이크'),
    hk('Zoom 카메라', 'alt+v', 'camera', '카메라'),
    hk('Teams 마이크', 'ctrl+shift+m', 'mic', '마이크'),
    hk('Teams 카메라', 'ctrl+shift+o', 'camera', '카메라'),
    hk('Meet 마이크', 'ctrl+d', 'mic', '마이크'),
    hk('Meet 카메라', 'ctrl+e', 'camera', '카메라'),
  ]]);
  // PC 도구: tools.ps1 (마지막 출력이 알림으로). 되돌릴 수 없는 건 길게 눌러야 실행
  const tool = (name, arg, icon, label = name) => ({ name, icon, make: () => K(label, icon, { type: 'command', command: `"%MYDECK%\\tools.cmd" ${arg}`, wait: true }) });
  const holdCmd = (name, icon, command, wait) => ({ name, sub: '길게 누르기', icon, make: () => K(name, icon, { type: 'none' }, { logic: { double: { type: 'none' }, hold: { type: 'command', command, wait } } }) });
  const holdAct = (name, icon, action, label = name) => ({ name, sub: '길게 누르기', icon, make: () => K(label, icon, { type: 'none' }, { logic: { double: { type: 'none' }, hold: action } }) });
  const act = (name, icon, action, label = name, extra = {}) => ({ name, icon, sub: extra.sub, make: () => K(label, icon, action, extra.key || {}) });
  g.push(['타이머 · PC 상태', [
    { name: '타이머', sub: '누르기: 시간 고르기 · 멈춤 / 길게: 취소', icon: 'timer', make: () => K('', 'timer', { type: 'timer', start: 'pick', min: 5, sec: 0, again: 'pause' }) },
    act('PC 상태', 'cpu', { type: 'stat', show: 'all' }, '', { sub: '출력 · 입력 · CPU · GPU · RAM' }),
    act('CPU 상태', 'cpu', { type: 'stat', show: 'cpuAll' }, '', { sub: '사용률 · 온도 · 클럭' }),
    act('GPU 상태', 'cpu', { type: 'stat', show: 'gpuAll' }, '', { sub: '사용률 · 온도 · 클럭' }),
    act('RAM 상태', 'layers', { type: 'stat', show: 'ramAll' }, '', { sub: '사용률 · 사용량 · 속도' }),
    act('드라이브 용량', 'layers', { type: 'stat', show: 'drives' }, '', { sub: '남은 · 전체' }),
    act('전력', 'bolt', { type: 'stat', show: 'power' }, '', { sub: '측정 합계 · CPU · GPU' }),
    act('마우스', 'crosshair', { type: 'stat', show: 'mouse' }, '', { sub: 'DPI · 폴링' }),
    act('키보드', 'keyboard', { type: 'stat', show: 'keyboard' }, '', { sub: '폴링' }),
    act('무선 키보드', 'keyboard', { type: 'stat', show: 'wireless' }, '', { sub: '연결 · 배터리' }),
    act('CPU 온도', 'flame', { type: 'stat', show: 'cputemp' }, '', { sub: '처음 한 번 PC에서 허용' }),
    act('CPU 클럭', 'cpu', { type: 'stat', show: 'cpuclock' }, ''),
    act('GPU 클럭', 'cpu', { type: 'stat', show: 'gpuclock' }, ''),
    act('출력 장치 이름', 'speaker', { type: 'stat', show: 'output' }, ''),
    act('입력 장치 이름', 'mic', { type: 'stat', show: 'input' }, ''),
    act('CPU 사용률', 'cpu', { type: 'stat', show: 'cpu' }, ''),
    act('GPU 사용률', 'cpu', { type: 'stat', show: 'gpu' }, ''),
    act('GPU 온도', 'flame', { type: 'stat', show: 'gputemp' }, ''),
    act('RAM 사용률', 'layers', { type: 'stat', show: 'ram' }, ''),
    act('네트워크 속도', 'wifi', { type: 'stat', show: 'net' }, ''),
    act('시계', 'clock', { type: 'clock', show: 'time' }, '', { sub: '시:분 · 시 · 분 · 초 따로도' }),
    act('달력', 'calendar', { type: 'calendar', show: 'today' }, '', { sub: '오늘 · 이번 달' }),
  ]]);
  g.push(['PC 도구', [
    ...(L.info?.pc ? [
      { name: '기상', sub: 'pc.ps1', icon: 'sun', make: () => K('기상', 'sun', { type: 'command', command: '"%MYDECK%\\pc.cmd" wake', wait: true }) },
      { name: '취침', sub: 'pc.ps1', icon: 'moon', make: () => K('취침', 'moon', { type: 'command', command: '"%MYDECK%\\pc.cmd" sleep', wait: true }) }] : []),
    act('다크 모드 전환', 'contrast', { type: 'screen', what: 'dark', mode: 'toggle' }, '다크 모드'),
    act('블루투스 켜기/끄기', 'bluetooth', { type: 'radio', what: 'bluetooth', mode: 'toggle' }, '블루투스'),
    act('와이파이 켜기/끄기', 'wifi', { type: 'radio', what: 'wifi', mode: 'toggle' }, '와이파이'),
    tool('전원 모드 바꾸기', 'power', 'bolt', '전원 모드'),
    act('고성능 모드', 'bolt', { type: 'power', what: 'plan', plan: 'high' }, '고성능'),
    act('균형 모드', 'bolt', { type: 'power', what: 'plan', plan: 'balanced' }, '균형'),
    act('글자 읽기', 'text', { type: 'tool', what: 'ocr' }, '글자 읽기', { sub: '화면 영역 → 글자 복사' }),
    act('색 고르기', 'crosshair', { type: 'tool', what: 'color' }, '색 고르기', { sub: '화면 색 → #코드 복사' }),
    act('항상 위', 'pin', { type: 'tool', what: 'topmost' }, '항상 위', { sub: '앞에 있는 창' }),
    act('응답 없는 프로그램 끝내기', 'close', { type: 'power', what: 'killHung' }, '응답 없음 끝내기'),
    tool('내 IP 복사', 'ip', 'wifi', 'IP 복사'),
    tool('DNS 비우기', 'dns', 'refresh'),
    tool('탐색기 다시 시작', 'explorer', 'folder', '탐색기 재시작'),
    tool('임시 파일 정리', 'temp', 'trash', '임시 파일'),
    holdCmd('휴지통 비우기', 'trash', '"%MYDECK%\\tools.cmd" bin', true),
    holdAct('절전', 'moon', { type: 'power', what: 'sleep' }),
    holdAct('다시 시작', 'refresh', { type: 'power', what: 'restart', min: 0 }),
    holdAct('시스템 종료', 'power', { type: 'power', what: 'shutdown', min: 0 }),
    holdAct('1시간 뒤 종료', 'clock', { type: 'power', what: 'shutdown', min: 60 }),
    act('예약 종료 취소', 'close', { type: 'power', what: 'cancel' }, '종료 취소'),
  ]]);
  g.push(['멀티 액션', [
    { name: '멀티 액션', icon: 'layers', make: () => K('', 'layers', { type: 'macro', steps: [], gap: 0 }) },
    { name: '멀티 액션 전환', sub: '두 멀티 액션을 번갈아', icon: 'repeat', make: () => K('', 'layers', { type: 'macro', steps: [] }, { state: { source: 'toggle', color: '#2c4f7c', icon: '', label: '', action: { type: 'macro', steps: [] } } }) },
    { name: 'Key Logic', sub: '누르기·두 번·길게 따로', icon: 'grid', make: () => K('', 'grid', { type: 'none' }, { logic: { double: { type: 'none' }, hold: { type: 'none' } } }) },
  ]]);
  g.push(['내비게이션', [
    { name: '폴더 만들기', icon: 'folder', make: () => K('폴더', 'folder', { type: 'folder' }, { keys: {} }) },
    { name: '다음 페이지', icon: 'arrow-right', make: () => ({ ...navKey('next') }) },
    { name: '이전 페이지', icon: 'arrow-left', make: () => ({ ...navKey('prev') }) },
    { name: '페이지로 이동', icon: 'bookmark', make: () => K('1페이지', 'bookmark', { type: 'nav', to: 'page', page: 1 }) },
    { name: '페이지 번호', icon: 'hash', make: () => K('', '', { type: 'pageIndicator' }, { labelSize: 160 }) },
    { name: '프로필 바꾸기', icon: 'user', make: () => K('', 'user', { type: 'profile', profile: profsOf(S.devId)[0]?.id || '' }) },
    { name: '가상 버튼판 보이기·숨기기', icon: 'grid', make: () => K('버튼판', 'grid', { type: 'deck', device: '' }) },
  ]]);
  g.push(['소리', [
    { name: '컴퓨터 볼륨 슬라이더', icon: 'volume', make: () => K('', 'volume', { type: 'slider', target: 'output', step: 2 }, { state: { source: 'outputMuted', icon: 'volume-off', color: '#9b2c2c', label: '' } }) },
    { name: '볼륨 +', icon: 'volume-up', make: () => K('볼륨 +', 'volume-up', { type: 'volume', mode: 'up', amount: 2 }, { repeat: true }) },
    { name: '볼륨 -', icon: 'volume-down', make: () => K('볼륨 -', 'volume-down', { type: 'volume', mode: 'down', amount: 2 }, { repeat: true }) },
    { name: '음소거', icon: 'volume-off', make: () => K('음소거', 'volume', { type: 'volume', mode: 'mute' }, { state: { source: 'outputMuted', icon: 'volume-off', color: '#9b2c2c', label: '' } }) },
    { name: '마이크 켜기/끄기', icon: 'mic', make: () => K('마이크', 'mic', { type: 'mic', mode: 'toggle' }, { state: { source: 'micMuted', icon: 'mic-off', color: '#9b2c2c', label: '마이크 꺼짐' } }) },
    { name: '마이크 볼륨 슬라이더', icon: 'mic', make: () => K('', 'mic', { type: 'slider', target: 'mic', step: 2 }) },
    ...L.out.map(n => ({ name: devShort(n), sub: '출력 장치', icon: 'headphones', make: () => K(devOld(n), 'headphones', { type: 'audioOut', device: n }, { state: { source: 'outputDevice', device: n, color: '#2c4f7c', icon: '', label: '' } }) })),
    { name: '프로그램 음소거', sub: '그 프로그램 소리만', icon: 'volume-off', make: () => K('', 'volume-off', { type: 'appVol', process: '', mode: 'mute', amount: 10 }) },
    { name: '프로그램 볼륨 +', sub: '그 프로그램 소리만', icon: 'volume-up', make: () => K('', 'volume-up', { type: 'appVol', process: '', mode: 'up', amount: 10 }, { repeat: true }) },
    { name: '프로그램 볼륨 -', sub: '그 프로그램 소리만', icon: 'volume-down', make: () => K('', 'volume-down', { type: 'appVol', process: '', mode: 'down', amount: 10 }, { repeat: true }) },
    { name: '프로그램 출력 장치', sub: '그 프로그램 소리만 다른 장치로', icon: 'headphones', make: () => K('', 'headphones', { type: 'appOut', process: '', device: '' }) },
    ...L.in.map(n => ({ name: devShort(n, 'in'), sub: '입력 장치 (마이크)', icon: 'mic', make: () => K(devOld(n), 'mic', { type: 'audioIn', device: n }, { state: { source: 'inputDevice', device: n, color: '#2c4f7c', icon: '', label: '' } }) })),
  ]]);
  g.push(['멀티뷰', [
    { name: '멀티뷰 폴더 (자동)', sub: '열린 방송이 배치대로', icon: 'grid', make: () => K('멀티뷰', 'grid', { type: 'folder' }, { auto: 'mv', keys: {} }) },
    ...[1, 2, 3, 4].map(s => ({ name: `${s}번 칸 볼륨 슬라이더`, icon: 'volume', make: () => K('', 'volume', { type: 'slider', target: 'mvTile', slot: s, step: 5 }, { state: { source: 'mvMuted', slot: s, icon: 'volume-off', color: '#9b2c2c', label: '' } }) })),
    ...[1, 2, 3, 4].map(s => ({ name: `${s}번 칸 크게 보기`, icon: 'eye', make: () => K('', 'eye', { type: 'mv', cmd: 'focus', slot: s }, { state: { source: 'mvFocus', color: '#2f6b4f', icon: '', label: '' } }) })),
    { name: '칸 볼륨 +', sub: '모든 칸', icon: 'volume-up', make: () => K('칸 +', 'volume-up', { type: 'mv', cmd: 'volAll', mode: 'up', amount: 5 }, { repeat: true }) },
    { name: '칸 볼륨 -', sub: '모든 칸', icon: 'volume-down', make: () => K('칸 -', 'volume-down', { type: 'mv', cmd: 'volAll', mode: 'down', amount: 5 }, { repeat: true }) },
    { name: '전체 음소거', icon: 'volume-off', make: () => K('전체 음소거', 'volume-off', { type: 'mv', cmd: 'muteAll' }, { state: { source: 'mvAllMuted', color: '#9b2c2c', icon: '', label: '' } }) },
    { name: '채팅 패널', icon: 'chat', make: () => K('채팅', 'chat', { type: 'mv', cmd: 'chatPanel' }, { state: { source: 'mvChat', color: '#2c4f7c', icon: '', label: '' } }) },
    { name: '전체 싱크', icon: 'refresh', make: () => K('싱크', 'refresh', { type: 'mv', cmd: 'sync' }) },
    { name: '전체화면', icon: 'monitor', make: () => K('전체화면', 'monitor', { type: 'mv', cmd: 'full' }, { state: { source: 'mvFull', color: '#2c4f7c', icon: '', label: '' } }) },
    { name: '크게 보기 해제', icon: 'grid', make: () => K('해제', 'grid', { type: 'mv', cmd: 'unfocus' }) },
  ]]);
  g.push(['모니터', [
    ...L.mons.flatMap(m => [
      { name: `${m.name} 밝기`, icon: 'sun', make: () => K('밝기', 'sun', { type: 'slider', target: 'brightness', monitor: m.key, step: 5 }) },
      { name: `${m.name} 명암`, icon: 'contrast', make: () => K('명암', 'contrast', { type: 'slider', target: 'contrast', monitor: m.key, step: 5 }) }]),
    { name: '모든 모니터 밝기', icon: 'sun', make: () => K('밝기', 'sun', { type: 'slider', target: 'brightness', monitor: 'all', step: 5 }) },
    ...L.mons.flatMap(m => [
      { name: `${m.name} 끄기 · 켜기`, sub: '이 모니터만', icon: 'monitor-off', make: () => K('모니터', 'monitor-off', { type: 'monitor', what: 'power', pmode: 'toggle', monitor: m.key }) },
      { name: `${m.name} 입력 전환`, sub: 'HDMI · DP', icon: 'cast', make: () => K('입력', 'cast', { type: 'monitor', what: 'input', input: '17', monitor: m.key }) },
      { name: `${m.name} 색 모드`, icon: 'rgb', make: () => K('색 모드', 'rgb', { type: 'monitor', what: 'preset', preset: '1', monitor: m.key }) }]),
  ]]);
  g.push(['화면', [
    { name: '주사율 전환', sub: '최대 → 144 → 60', icon: 'monitor', make: () => K('주사율', 'monitor', { type: 'screen', what: 'refresh', cycle: '최대, 144, 60', monitor: L.mons[0]?.key || 'all' }) },
    { name: '해상도', icon: 'monitor', make: () => K('해상도', 'monitor', { type: 'screen', what: 'resolution', res: '1920x1080', res2: '', monitor: L.mons[0]?.key || 'all' }) },
    { name: 'HDR 켜기 · 끄기', icon: 'sun', make: () => K('HDR', 'sun', { type: 'screen', what: 'hdr', mode: 'toggle', monitor: 'all' }) },
    { name: '화면 확장', icon: 'monitor', make: () => K('확장', 'monitor', { type: 'screen', what: 'mode', smode: 'extend' }) },
    { name: '화면 복제', icon: 'copy', make: () => K('복제', 'copy', { type: 'screen', what: 'mode', smode: 'clone' }) },
    { name: '첫 화면만', icon: 'monitor', make: () => K('첫 화면만', 'monitor', { type: 'screen', what: 'mode', smode: 'internal' }) },
    { name: '화면 세로', icon: 'refresh', make: () => K('세로', 'refresh', { type: 'screen', what: 'rotate', deg: '90', monitor: L.mons[0]?.key || 'all' }) },
    { name: '화면 가로', icon: 'refresh', make: () => K('가로', 'refresh', { type: 'screen', what: 'rotate', deg: '0', monitor: L.mons[0]?.key || 'all' }) },
  ]]);
  // 다른 조명 프로그램(iCUE·시냅스 등): 직접 조종은 못 해서 '열기'와 '프로필 단축키' 버튼으로
  const otherRgb = (L.rgb?.others || []).flatMap(o => [
    { name: `${o.name} 열기`, icon: 'rgb', make: () => K(o.name, 'rgb', { type: 'program', path: o.path, args: '', hold: 'none', showRunning: true }) },
    { name: `${o.name} 프로필 단축키`, sub: `${o.name} 프로필 단축키 입력`, icon: 'keyboard', make: () => K('조명', 'bulb', { type: 'hotkey', keys: '' }) }]);
  if (!L.rgb?.available && otherRgb.length) g.push(['조명', otherRgb]);
  if (L.rgb?.available) g.push(['조명', [
    { name: '지금 조명', sub: '적용 중인 프로필 이름', icon: 'bulb', make: () => K('', 'bulb', { type: 'rgb', mode: 'now' }) },
    { name: '색 고르기', icon: 'rgb', make: () => K('조명 색', 'rgb', { type: 'rgb', mode: 'pick' }) },
    { name: '조명 끄기', icon: 'bulb', make: () => K('조명 끄기', 'bulb', { type: 'rgb', mode: 'off' }) },
    { name: '다음 프로필', icon: 'arrow-right', make: () => K('다음 조명', 'arrow-right', { type: 'rgb', mode: 'next' }) },
    { name: '이전 프로필', icon: 'arrow-left', make: () => K('이전 조명', 'arrow-left', { type: 'rgb', mode: 'prev' }) },
    { name: '어둡게 전환', icon: 'moon', make: () => K('어둡게', 'moon', { type: 'rgb', mode: 'dark' }) },
    { name: '조명 프로필 폴더 (자동)', icon: 'folder', make: () => K('조명 프로필', 'folder', { type: 'folder' }, { auto: 'rgbProfiles', keys: {} }) },
    ...RGB_COMMON.map(([n, hex]) => ({ name: n, sub: '색 지정', color: hex, make: () => K(n, '', { type: 'rgb', mode: 'color', color: hex }, { color: hex, hideLabel: false }) })),
    ...otherRgb,
  ]]);
  g.push(['사운드보드', [
    { name: '소리 재생', icon: 'music', make: () => K('', 'music', { type: 'sound', file: '', volume: 100 }) },
    { name: '소리 모두 멈추기', icon: 'stop', make: () => K('멈춤', 'stop', { type: 'soundStop' }) },
  ]]);
  // id 매기기
  g.forEach(([, items], gi) => items.forEach((it, ii) => it.id = gi + '.' + ii));
  return g;
}
const libItem = id => { const [gi, ii] = id.split('.').map(Number); return libGroups()[gi]?.[1][ii]; };

let libQuery = '', libClosed = new Set(JSON.parse(localStorage.getItem('deck.libClosed') || '[]'));
function addFromLibrary(place, id) {
  const empty = cells().filter(c => c.kind === 'empty' && c.pos >= 0);
  const target = empty.find(c => c.pos === S.sel) || empty[0];
  if (!target && (!inFolder() || cap() < 2)) return toast('빈 칸이 없어요. 페이지 아래 +로 추가할 수 있어요.', true);
  const pos = target?.pos ?? firstFreeIn(contOf(), 1);
  if (!target && cap() > 1) S.sub = Math.floor((pos-1)/(cap()-1));
  place(id, pos);
  showProperties();
  const key = $(`.ed .key[data-pos="${pos}"]`);
  if (key && !matchMedia('(prefers-reduced-motion: reduce)').matches)
    key.animate([{scale:'.84',opacity:.4},{scale:'1.045',offset:.68},{scale:'1',opacity:1}],{duration:260,easing:'ease-out'});
}
function placementHint() {
  const slots = cells().filter(c => c.kind === 'empty' && c.pos >= 0);
  const target = slots.find(c => c.pos === S.sel) || slots[0];
  return target ? `${target.pos+1}번 칸` : inFolder() ? '폴더에 추가' : '빈 칸 없음';
}
function drawLib(box) {
  const q = libQuery.trim().toLowerCase().replaceAll('음량','볼륨');
  const groups = libGroups().map(([name, items]) => [name, items.filter(it => !q || (it.name + ' ' + (it.sub || '') + ' ' + name).toLowerCase().includes(q))]).filter(([, it]) => it.length);
  const dws = drawerOf().filter(d => !q || [d.label, TYPES[d.action?.type]?.name].join(' ').toLowerCase().includes(q));
  // 이 칸 전체가 서랍. 내가 만든 버튼은 맨 위 '내가 만든 버튼' 항목에 목록으로
  const MINE = '내가 만든 버튼';
  if (!q && !localStorage.getItem('deck.libClosed') && !libClosed.size)
    libClosed = new Set(groups.slice(1).map(([name]) => name));
  const dwIcon = d => { const L = look(d); return L.image ? `<span class="ib img"><img src="${esc(L.image)}" alt="" draggable="false"></span>` : `<span class="ib" ${d.color ? `style="background:${esc(d.color)}"` : ''}>${L.icon ? svg(L.icon) : ''}</span>`; };
  const drawerHTML = `<div class="drawer"><button class="btn make" data-make>${svg('plus')} 재사용할 버튼 만들기</button></div>
    ${!groups.length && !dws.length ? '<div class="no-actions">검색 결과가 없어요. 다른 이름으로 찾아보세요.</div>' : ''}
    ${dws.length ? `<div class="cat mine ${libClosed.has(MINE) && !q ? 'closed' : ''}">
      <button data-cat="${MINE}">${svg('arrow-down')}${MINE}</button>
      <div class="items">${dws.map(d => `<div class="item" draggable="true" data-dw="${esc(d.id)}">
        ${dwIcon(d)}<span>${esc(keyName(d))}</span>
        <button class="dmore" data-dwmenu="${esc(d.id)}" title="고치기·복제·지우기">${svg('pencil')}</button></div>`).join('')}</div></div>` : ''}`;
  // 찾기 칸은 한 번만 만들고 목록만 다시 그림 (칸을 새로 만들면 한글 조합이 끊겨 'ㅊㅣ'처럼 풀림)
  if (!$('.search input', box)) {
    box.innerHTML = `<div class="search">
      <div class="lib-title"><b>동작 추가</b></div>
      <p class="studio-help">${placementHint()}</p>
      <label>${svg('search')}<input class="inp" type="search" aria-label="동작 검색" placeholder="앱, 단축키, 음량 검색" value="${esc(libQuery)}" spellcheck="false"></label></div><div class="list"></div>`;
    const inp = $('input', box);
    inp.oninput = () => { libQuery = inp.value; drawLib(box); $('.list', box).scrollTop = 0; };
    inp.enterKeyHint = 'search';
    inp.onkeydown = e => { if (e.key === 'Enter' && !e.isComposing) inp.blur(); };
    // 폰: 버튼판 아래에 있어 결과가 키보드에 가려짐 → 찾는 동안은 검색 칸을 화면 위로 올림
    inp.onfocus = () => { if (!narrow()) return; box.classList.add('finding'); for (const ms of [60, 450]) setTimeout(() => { if (document.activeElement === inp) $('.search', box).scrollIntoView({ block: 'start' }); }, ms); };
    inp.onblur = () => setTimeout(() => { if (!libQuery) box.classList.remove('finding'); }, 300);
  }
  $('.list', box).innerHTML = `${drawerHTML}${groups.map(([name, items]) => `<div class="cat ${libClosed.has(name) && !q ? 'closed' : ''}">
      <button data-cat="${esc(name)}">${svg('arrow-down')}${esc(name)}<small>${items.length}</small></button>
      <div class="items">${items.map(it => `<div class="item" draggable="true" data-lib="${it.id}">
        <span class="ib ${it.color ? 'c' : ''}" ${it.color ? `style="background:${it.color}"` : ''}>${it.icon ? svg(it.icon) : ''}</span>
        <span>${esc(it.name)}${it.sub ? `<small>${esc(it.sub)}</small>` : ''}</span></div>`).join('')}</div></div>`).join('')}`;
  $$('[data-cat]', box).forEach(b => {
    const cat = b.parentElement;
    b.setAttribute('aria-expanded', String(!cat.classList.contains('closed')));
    b.onclick = () => {
      const closed = cat.classList.toggle('closed');
      b.setAttribute('aria-expanded', String(!closed));
      if (!closed) studioMotion($('.items', cat), 0, -6);
      if (q) return;
      if (closed) libClosed.add(b.dataset.cat); else libClosed.delete(b.dataset.cat);
      localStorage.setItem('deck.libClosed', JSON.stringify([...libClosed]));
    };
  });
  $$('[data-lib], [data-dw]', box).forEach(el => {
    el.tabIndex = 0; el.setAttribute('role', 'button');
    el.onkeydown = e => { if (e.target === el && ['Enter',' '].includes(e.key)) { e.preventDefault(); el.click(); } };
  });
  $$('[data-lib]', box).forEach(el => {
    el.addEventListener('dragstart', e => e.dataTransfer.setData('text/plain', 'lib:' + el.dataset.lib));
    el.addEventListener('click', () => addFromLibrary(placeLib, el.dataset.lib));
  });
  // 서랍
  $('[data-make]', box).onclick = () => openMaker();
  $$('[data-dw]', box).forEach(el => {
    el.addEventListener('dragstart', e => e.dataTransfer.setData('text/plain', 'drawer:' + el.dataset.dw));
    el.addEventListener('click', e => {
      if (!e.target.closest('[data-dwmenu]')) addFromLibrary(placeDrawer, el.dataset.dw);
    });
  });
  $$('[data-dwmenu]', box).forEach(b => b.onclick = e => { e.stopPropagation(); drawerMenu(e, b.dataset.dwmenu); });
  // 칸의 버튼을 서랍으로 끌어 저장
  box.onpointerover = e => {
    if (!e.target.closest('[data-lib], [data-dw]') || e.pointerType !== 'mouse') return;
    const grid = $('.ed .grid');
    const slot = grid?.querySelector('.key.slot.selk') || grid?.querySelector('.key.slot');
    slot?.classList.add('next-slot');
  };
  box.onpointerout = e => {
    if (!e.relatedTarget?.closest?.('[data-lib], [data-dw]')) $('.ed .next-slot')?.classList.remove('next-slot');
  };
  const zone = box;
  zone.ondragover = e => { if ([...e.dataTransfer.types].includes('text/plain')) { e.preventDefault(); zone.classList.add('over'); } };
  zone.ondragleave = e => { if (!zone.contains(e.relatedTarget)) zone.classList.remove('over'); };
  zone.ondrop = e => {
    zone.classList.remove('over');
    const data = e.dataTransfer.getData('text/plain');
    if (!data.startsWith('key:')) return;
    e.preventDefault();
    keyToDrawer(+data.slice(4));
  };
}
const needsInput = a => !!a && ['path', 'url', 'keys', 'text', 'command', 'file', 'process'].some(f => f in a && !a[f]);
function placeLib(id, pos) {
  const it = libItem(id);
  if (!it) return;
  const k = { id: newId(), image: '', color: '#262626', ...it.make() };
  edit(cfg => { contOf(cfg).keys[pos] = k; }, { inspector: false });
  S.sel = pos; S.logicTab = 'press'; S.stateTab = 1;
  S.actFor = needsInput(k.action) ? k.id : null;
  renderGrid(); drawInspector();
  if (k.action?.type === 'url' && k.action.url) autoSiteIcon(k.id, k.action.url);
}
/// 아래에서 올라오는 창. 버튼 만들기 창(.keep) 위에는 겹쳐서 뜸
/// 패치노트 (CHANGELOG.md): ## 버전 → 제목, - → 줄. 설정 위에 겹쳐 열고, 위 막대의 '뒤로'로 설정으로 돌아감
async function showNotes() {
  let md = '';
  try { const r = await fetch('/changelog.md', { cache: 'no-cache' }); if (r.ok) md = await r.text(); } catch (_) { }
  if (!md) return toast('패치노트를 못 읽음', true);
  let h = '', open = false;
  for (const ln of md.split(/\r?\n/)) {
    if (ln.startsWith('## ')) { if (open) h += '</ul>'; h += `<h4>${esc(ln.slice(3))}</h4><ul>`; open = true; }
    else if (ln.startsWith('- ') && open) h += `<li>${esc(ln.slice(2))}</li>`;
  }
  if (open) h += '</ul>';
  const o = sheet(`<div class="sbar"><button class="sback" data-back>${svg('arrow-left')}<span>뒤로</span></button><b>패치노트</b><span></span></div><div class="notes">${h}</div>`, null, true);
  $('[data-back]', o).onclick = () => o.remove();
}
/// stack: 지금 열린 창 위에 겹쳐 열기 (닫으면 아래 창이 그대로 보임)
function sheet(html, onClose, stack) {
  if (!stack) $$('.overlay:not(.keep)').forEach(x => x.remove());
  const o = document.createElement('div');
  o.className = 'overlay';
  o.innerHTML = `<div class="sheet">${html}</div>`;
  o.addEventListener('pointerdown', e => { o._d = e.target === o; });
  o.addEventListener('click', e => { if (e.target === o && o._d) { o.remove(); onClose?.(); } });
  document.body.appendChild(o);
  return o;
}

// ---------------- 내 버튼 서랍 ----------------
// 직접 만든 버튼은 서랍(cfg.drawer)에 먼저 들어가고, 거기서 칸으로 끌어다 놓아요.
// 칸에 놓인 버튼은 src로 서랍 버튼과 연결돼서, 어느 쪽을 고쳐도 같은 서랍 버튼에서 나온 버튼이 모두 같이 바뀌어요.
// (폴더 안쪽 키는 칸마다 따로: 같이 바뀌지 않음)
const drawerOf = (cfg = S.cfg) => (cfg.drawer ||= []);
const drawerItem = (id, cfg = S.cfg) => id ? drawerOf(cfg).find(x => x.id === id) : null;
/// 모든 프로필·페이지·폴더·고정 키를 돌기
function forEachKey(cfg, fn) {
  const go = c => { for (const k of Object.values(c?.keys || {})) { if (!k || typeof k !== 'object') continue; fn(k); if (k.keys) go(k); } };
  for (const p of cfg.profiles || []) { (p.pages || []).forEach(go); if (p.pinned) go({ keys: p.pinned }); }
}
/// 서랍 버튼 id에 연결된 놓인 버튼 수
function linkedCount(id) { let n = 0; forEachKey(S.cfg, k => { if (k.src === id) n++; }); return n; }
/// 키 하나가 바뀌었을 때: 서랍 버튼이면 놓인 버튼들에, 놓인 버튼이면 서랍과 다른 놓인 버튼들에 반영
const LINK_FUNC = ['action', 'logic', 'repeat', 'label', 'state'];
function propagate(cfg, k, dwId) {
  if (!dwId) return;   // 놓인 버튼을 꾸민 건 그 버튼만
  const d = drawerItem(dwId, cfg);
  if (!d) return;
  forEachKey(cfg, x => {
    if (x.src !== dwId) return;
    for (const f of LINK_FUNC) { if (d[f] === undefined) delete x[f]; else x[f] = clone(d[f]); }
  });
}
/// 서랍 버튼을 칸에 놓기 (연결된 복사본)
function placeDrawer(id, pos) {
  const d = drawerItem(id);
  if (!d) return;
  const k = reId(clone(d));
  k.src = id;
  edit(cfg => { contOf(cfg).keys[pos] = k; }, { inspector: false });
  S.sel = pos; S.logicTab = 'press'; S.stateTab = 1;
  S.actFor = needsInput(k.action) ? k.id : null;
  renderGrid(); drawInspector();
}
/// 칸의 버튼을 서랍에 넣기 (그 칸 버튼도 서랍과 연결됨)
function keyToDrawer(pos) {
  const k = contOf().keys?.[pos];
  if (!k) return;
  if (k.src && drawerItem(k.src)) return toast('이미 내가 만든 버튼에 있음');
  const d = clone(k); d.id = newId(); delete d.src;
  edit(cfg => { drawerOf(cfg).push(d); const kk = contOf(cfg).keys[pos]; if (kk) kk.src = d.id; });
  toast('내가 만든 버튼에 추가됨');
  redrawLib();
}
function redrawLib() { const l = $('.ed .lib'); if (l) drawLib(l); }
/// 빈 칸 고르기 모드 (폰: 서랍 버튼을 누른 뒤 놓을 칸을 누름)
function startPlacing(id) {
  S.placing = id;
  if (narrow()) $('.ed')?.scrollTo({top:0, behavior:motionScroll()});
  renderCrumbs();
  toast('놓을 빈 칸 선택');
}
function drawerMenu(e, id) {
  const d = drawerItem(id);
  if (!d) return;
  ctxMenu(e, [
    ['고치기', () => openMaker(id)],
    ['복제', () => { const c = reId(clone(d)); edit(cfg => { const arr = drawerOf(cfg); arr.splice(arr.findIndex(x => x.id === id) + 1, 0, c); }, { inspector: false }); redrawLib(); }],
    null,
    ['목록에서 지우기', () => {
      const n = linkedCount(id);
      if (!confirm(n ? `목록에서 삭제하시겠습니까? (이미 놓은 버튼 ${n}개는 유지)` : '목록에서 삭제하시겠습니까?')) return;
      edit(cfg => { cfg.drawer = drawerOf(cfg).filter(x => x.id !== id); forEachKey(cfg, k => { if (k.src === id) delete k.src; }); });
      redrawLib();
    }],
  ]);
}

// ---------------- 기능 만들기 창 ----------------
// 1단계: 무엇을 할지 고르기 → 서랍에 새 버튼이 생기고 2단계: 설정(하는 일·모양·고급) → "서랍에 넣기"
function openMaker(editId) {
  closeMaker(true);
  S.stateTab = 1;
  const o = sheet('<div class="maker"></div>', () => closeMaker());
  o.classList.add('keep', 'makersheet');
  if (editId) { S.dw = editId; S.dwNew = false; drawMakerEdit(); }
  else { o.classList.add('mkwide'); drawMakerPick(); }
}
function closeMaker(silent) {
  $$('.overlay.makersheet').forEach(x => x.remove());
  if (S.dw === null || S.dw === undefined) return;
  S.dw = null; S.dwNew = false;
  if (!silent) { drawInspector(); redrawLib(); }
}
// 버튼 만들기: 켤 프로그램·열 사이트를 하나 이상 고르면 → 버튼 하나 (여러 개면 차례로 다 실행)
let MK = { items: [], tab: 'prog', q: '' };
async function loadApps() {
  if (S.apps) return S.apps;
  try { S.apps = (await api('/api/apps')).apps || []; } catch (_) { S.apps = []; }
  return S.apps;
}
const appIcon = (path, size = 48) => `/api/app-icon?s=${size}&p=${encodeURIComponent(path)}`;
const siteName = u => { try { return new URL(u).hostname.replace(/^www\./, ''); } catch (_) { return u; } };
function drawMakerPick(anim) {
  const box = $('.makersheet .maker');
  if (!box) return;
  const q = MK.q.trim().toLowerCase();
  const itemHTML = (it, i) => `<div class="mkit ${anim === i ? 'mkin' : ''}" data-i="${i}">
      ${it.kind === 'program' ? `<img src="${appIcon(it.path, 32)}" alt="" onerror="this.replaceWith(Object.assign(document.createElement('span'),{className:'gi'}))">` : `<span class="gi">${svg('globe')}</span>`}
      <span class="nm">${esc(it.name)}</span><button class="tool" data-rm="${i}" title="빼기">${svg('close')}</button></div>`;
  const apps = (S.apps || []).filter(a => !q || a.name.toLowerCase().includes(q));
  const picker = MK.tab === 'site'
    ? `<div class="mksite"><input class="inp" data-url placeholder="https://" spellcheck="false" autocomplete="off"><button class="btn primary" data-addurl>${svg('plus')}</button></div>`
    : `<input class="inp" data-mq placeholder="찾기" value="${esc(MK.q)}" spellcheck="false" autocomplete="off">
      <div class="mkapps">${S.apps ? apps.map(a => `<button class="mkapp" data-app="${esc(a.path)}" title="${esc(a.name)}"><img src="${appIcon(a.path)}" alt="" loading="lazy" onerror="this.style.visibility='hidden'"><span>${esc(a.name)}</span></button>`).join('') : '<div class="dim mkload">…</div>'}
        ${S.local ? `<button class="mkapp other" data-browse><span class="gi">${svg('folder')}</span><span>직접 찾기</span></button>` : ''}</div>`;
  box.innerHTML = `<div class="pane mk">
    <h2>버튼 만들기<span class="sp"></span><button class="tool" data-mx>${svg('close')}</button></h2>
    <div class="mkitems ${MK.items.length ? '' : 'empty'}">${MK.items.map(itemHTML).join('')}</div>
    <div class="seg mktabs"><button class="${MK.tab === 'prog' ? 'on' : ''}" data-tab="prog">${svg('window')}프로그램</button><button class="${MK.tab === 'site' ? 'on' : ''}" data-tab="site">${svg('globe')}사이트</button></div>
    ${picker}
  </div>
  <div class="mfoot"><button class="btn" data-mx>취소</button><span class="sp"></span><button class="btn primary" data-mkdone ${MK.items.length ? '' : 'disabled'}>만들기</button></div>`;
  const add = it => { MK.items.push(it); drawMakerPick(MK.items.length - 1); };
  const inp = $('[data-mq]', box);
  // 찾기: 칸을 다시 만들지 않고 목록만 숨김/보임 (다시 만들면 한글 조합이 끊김)
  if (inp) inp.oninput = () => {
    MK.q = inp.value; const q2 = MK.q.trim().toLowerCase();
    $$('[data-app]', box).forEach(b => b.hidden = !!q2 && !b.title.toLowerCase().includes(q2));
  };
  const url = $('[data-url]', box);
  const addUrl = () => {
    let u = url.value.trim();
    if (!u) return url.focus();
    if (!/^[a-z][a-z0-9+.-]*:/i.test(u)) u = 'https://' + u;
    add({ kind: 'url', url: u, name: siteName(u) });
    $('.makersheet [data-url]')?.focus();
  };
  if (url) { url.onkeydown = e => { if (e.key === 'Enter') addUrl(); }; if (anim === undefined) url.focus(); }
  box.onclick = async e => {
    const b = e.target.closest('button');
    if (!b) return;
    if (b.hasAttribute('data-mx')) { MK = { items: [], tab: 'prog', q: '' }; return closeMaker(); }
    if (b.dataset.tab) { MK.tab = b.dataset.tab; return drawMakerPick(); }
    if (b.dataset.rm !== undefined) {
      const row = b.closest('.mkit'); row.classList.add('out');
      setTimeout(() => { MK.items.splice(+b.dataset.rm, 1); drawMakerPick(); }, 160);
      return;
    }
    if (b.dataset.app) { const a = S.apps.find(x => x.path === b.dataset.app); b.classList.add('picked'); return add({ kind: 'program', path: a.path, name: a.name }); }
    if (b.hasAttribute('data-browse')) {
      try { const r = await api('/api/pick-file', {}); if (r.path) add({ kind: 'program', path: r.path, name: r.path.split(/[\\/]/).pop().replace(/\.[^.]+$/, '') }); } catch (err) { toast(err.message, true); }
      return;
    }
    if (b.hasAttribute('data-addurl')) return addUrl();
    if (b.hasAttribute('data-mkdone')) return finishMaker(b);
  };
  if (!S.apps && MK.tab === 'prog') loadApps().then(() => drawMakerPick());
}
async function finishMaker(btn) {
  const items = MK.items;
  if (!items.length) return;
  btn.disabled = true;
  const act = it => it.kind === 'program' ? { type: 'program', path: it.path, args: '', hold: 'none', showRunning: true } : { type: 'url', url: it.url };
  const first = items[0];
  let image = '';
  const prog = items.find(x => x.kind === 'program');
  if (prog) { try { image = (await api('/api/app-key', { path: prog.path })).url || ''; } catch (_) { } }
  const d = {
    id: newId(), label: first.name, icon: image ? '' : first.kind === 'url' ? 'globe' : 'window', image, imageFit: 'contain', color: '#262626',
    action: items.length === 1 ? act(first) : { type: 'macro', gap: 0, steps: items.map(act) },
  };
  edit(cfg => drawerOf(cfg).unshift(d), { inspector: false });
  if (!image && first.kind === 'url') autoSiteIcon(d.id, first.url);
  MK = { items: [], tab: 'prog', q: '' };
  closeMaker();
  S.dwNew = false;
  redrawLib();
  requestAnimationFrame(() => $(`.lib [data-dw="${CSS.escape(d.id)}"]`)?.classList.add('newin'));
}
function drawMakerEdit() {
  const box = $('.makersheet .maker');
  if (!box) return;
  const n = S.dwNew ? 0 : linkedCount(S.dw);
  box.innerHTML = `<div class="mtop"><b>${S.dwNew ? '버튼 만들기' : '버튼 고치기'}</b>${n ? `<span class="dim">놓인 버튼 ${n}개 함께 변경</span>` : ''}</div>
    <div class="insp dw-insp"></div>
    <div class="mfoot">${S.dwNew ? '<button class="btn" data-mcancel>취소</button>' : ''}<span class="sp"></span><button class="btn primary" data-mdone>${S.dwNew ? '만들기' : '완료'}</button></div>`;
  $('[data-mcancel]', box)?.addEventListener('click', () => {
    const id = S.dw;
    edit(cfg => { cfg.drawer = drawerOf(cfg).filter(x => x.id !== id); }, { inspector: false });
    closeMaker();
  });
  $('[data-mdone]', box).onclick = () => { const isNew = S.dwNew; closeMaker(); if (isNew) toast('내가 만든 버튼에 추가됨'); };
  drawInspector();
}

// ---------------- 이미지 넣기 (끌어다 놓기·붙여넣기) ----------------
/// 끌어다 놓은 것에서 이미지 주소 얻기: 파일, 웹페이지 그림, data: 주소
async function imageFromTransfer(dt) {
  const file = [...(dt?.files || [])].find(f => f.type.startsWith('image/'));
  if (file) return (await api('/api/icon', { data: await shrinkImage(file) })).url;
  let url = (dt?.getData('text/uri-list') || '').split('\n').map(s => s.trim()).find(s => s && !s.startsWith('#')) || '';
  const html = dt?.getData('text/html') || '';
  const m = /<img[^>]+src=["']([^"']+)["']/i.exec(html);
  if (m) url = m[1].replace(/&amp;/g, '&');
  if (!url) return null;
  if (/^data:image\//i.test(url)) return (await api('/api/icon', { data: url })).url;
  if (/^https?:\/\//i.test(url)) return (await api('/api/icon-fetch', { url })).url;
  return null;
}
const hasImageDrag = dt => [...(dt?.types || [])].some(t => t === 'Files' || t === 'text/uri-list' || t === 'text/html');
/// 고른 키(서랍 버튼 포함)에 이미지 넣기. 흐리게는 버튼판 '그림 불투명도'로
function setImageOnSel(url) {
  const k = selKey();
  if (!k) return;
  if (S.stateTab === 2 && k.state) return setKey('state.image', url, true);
  if (k.imageOpacity === undefined) setKey('imageOpacity', 100);
  if (k.imageFit === undefined) setKey('imageFit', S.cfg.settings.imageFit || 'cover');
  setKey('image', url, true);
}
addEventListener('paste', async e => {
  if (!S.edit || !selKey()) return;
  const file = [...(e.clipboardData?.files || [])].find(f => f.type.startsWith('image/'));
  if (!file) return;
  e.preventDefault();
  try { setImageOnSel((await api('/api/icon', { data: await shrinkImage(file) })).url); toast('이미지 적용됨'); }
  catch (err) { toast(err.message, true); }
});

// ---------------- 속성 창 ----------------
/// 고친 대상: 기능 만들기 창이 열려 있으면 그 서랍 버튼, 아니면 고른 칸의 키
const selKey = () => S.dw ? drawerItem(S.dw) || null : S.sel === null ? null : contOf().keys?.[S.sel] || null;
/// 고른 키 고치기 (경로 = 키 안의 경로). 서랍과 연결된 버튼이면 같은 서랍 버튼에서 나온 버튼 모두에 반영
function setKey(path, v, redraw = false) {
  const pos = S.sel, dw = S.dw;
  let siteFor = null;
  edit(cfg => {
    const k = dw ? drawerItem(dw, cfg) : contOf(cfg).keys?.[pos];
    if (!k) return;
    const followDevice = k.state?.device === k.action?.device;
    if (path === 'image') swapPic(k, v);
    if (v === undefined) delP(k, path); else setP(k, path, v);
    if (path === 'action.device' && audioDeviceKey(k) && k.state?.source === (k.action.type === 'audioOut' ? 'outputDevice' : 'inputDevice') && followDevice) k.state.device = v;
    if (path === 'image') delete k.imgAuto;   // 직접 고른 그림은 사이트 아이콘으로 안 덮음
    if (path === 'action.url' && k.action?.type === 'url') siteFor = k;
    if (DECOR_F.includes(path)) setDeckDecor(cfg, k);
    propagate(cfg, k, dw);
  }, { inspector: redraw });
  if (!redraw) refreshPreview();
  if (dw) redrawLibSoon();
  if (siteFor) autoSiteIcon(siteFor.id, siteFor.action.url);
}
/// 사이트 주소 버튼: 그 사이트 아이콘을 PC가 받아 버튼 그림으로 (그림이 없거나 전에 자동으로 넣은 것일 때만)
const siteIconT = {};
function autoSiteIcon(id, url) {
  clearTimeout(siteIconT[id]);
  if (!/^https?:\/\/[^\/\s]+\.[^\/\s]{2,}/i.test(url || '')) return;
  siteIconT[id] = setTimeout(async () => {
    let r; try { r = await api('/api/site-icon', { url }); } catch (_) { return; }
    if (!r?.url) return;
    let hit = false;
    const put = k => { if (k?.id === id && (!k.image || k.imgAuto) && k.action?.url === url) { swapPic(k, r.url); k.image = r.url; k.imgAuto = true; k.imageFit = 'contain'; k.imageOpacity ??= 100; k.icon = ''; hit = true; } };
    edit(cfg => { forEachKey(cfg, put); (cfg.drawer || []).forEach(put); }, { inspector: false });
    if (hit) { refreshPreview(); redrawLibSoon(); }
  }, 600);
}
/// 연결된 다른 버튼에 퍼뜨리지 않고 이 칸의 키만 고치기 (연결 끊기 등)
function setKeyRaw(path, v) {
  const pos = S.sel;
  edit(cfg => { const k = contOf(cfg).keys?.[pos]; if (!k) return; if (v === undefined) delP(k, path); else setP(k, path, v); });
}
let libT;
function redrawLibSoon() { clearTimeout(libT); libT = setTimeout(redrawLib, 400); }
const audioDeviceKey = k => ['audioIn', 'audioOut'].includes(k.action?.type);
function refreshPreview() {
  const k = selKey(), pv = S.dw ? $('.makersheet #pv') : $('.ed #pv');
  if (!k || !pv) return;
  const on = S.stateTab === 2 && !!k.state;
  pv.innerHTML = keyHTML(k, { preview: true, forceOn: on, devicePreview: audioDeviceKey(k) && (!k.state || on) });
  imgFrame();
}
function imgFrame() {
  const box = S.dw ? $('.makersheet .ibox.pan') : $('.ed .ibox.pan'); if (!box) return;
  const img = $('#pv .key .ico img', box); let f = $('.ifr', box);
  if (!img) { f?.remove(); return; }
  if (!img.naturalWidth) { img.addEventListener('load', imgFrame, { once: true }); return; }
  if (!f) { f = document.createElement('div'); f.className = 'ifr'; f.innerHTML = '<i class="ifh tl"></i><i class="ifh tr"></i><i class="ifh bl"></i><i class="ifh br"></i>'; box.prepend(f); }
  const R = img.getBoundingClientRect(), B = box.getBoundingClientRect(), sc = B.width / (box.offsetWidth || B.width);
  const cover = getComputedStyle(img).objectFit === 'cover';
  const s = (cover ? Math.max : Math.min)(R.width / img.naturalWidth, R.height / img.naturalHeight);
  const w = img.naturalWidth * s, h = img.naturalHeight * s;
  // 꽉 채우기는 그림 칸은 그대로 두고 칸 안에서 그림만 옮김(object-position) → 옮긴 만큼 더함
  const kr = img.closest('.key').getBoundingClientRect(), ks = getComputedStyle(img.closest('.key'));
  const dx = cover ? kr.width * (+ks.getPropertyValue('--ixn') || 0) / 100 : 0, dy = cover ? kr.height * (+ks.getPropertyValue('--iyn') || 0) / 100 : 0;
  f.style.cssText = `left:${(R.left - B.left + (R.width - w) / 2 + dx) / sc}px;top:${(R.top - B.top + (R.height - h) / 2 + dy) / sc}px;width:${w / sc}px;height:${h / sc}px`;
}

function iconPicker(path, cur) {
  return `<div class="picker"><button class="none ${!cur ? 'on' : ''}" data-icon="" data-path="${path}">없음</button>${Object.keys(ICONS)
    .map(n => `<button class="${cur === n ? 'on' : ''}" data-icon="${n}" data-path="${path}" title="${n}">${svg(n, 2)}</button>`).join('')}</div>`;
}
/// 배경색: 버튼 모양 네모 상자들. 누르면 바로 적용. 맨 끝 상자 = 직접 고르기
/// 효과 칸(누르면 바로) + 세부 조절 + 테두리·빛 색 + 그라데이션 + 모두 적용
function applyPreset(profile, id) {
  const decor = profile.decor ||= {};
  for (const [f, value] of Object.entries(FX_PRESET[id] || {})) {
    if (value === undefined) delete decor[f]; else decor[f] = value;
  }
}
function effectSample(k, decor) {
  const view = k && look(k, k === selKey() ? S.stateTab === 2 : undefined);
  return { ...decor, id:'sample', icon:view?.icon || 'star', image:view?.image || '',
    color:view?.color ?? '#294da8', imageFit:k?.imageFit, imageZoom:k?.imageZoom,
    imageX:k?.imageX, imageY:k?.imageY, iconColor:k?.iconColor, bgOpacity:k?.bgOpacity };
}
function effectTiles(k, attr, cur) {
  return FX_LIST.map(([id, name]) => {
    const pk = { ...k, ...FX_PRESET[id], label: '', hideLabel: true };
    const tile = keyHTML0(pk, { preview: true, forceOn: false })
      .replace('<button ', `<button type="button" aria-label="${name}" aria-pressed="${id === cur}" `);
    return `<div class="fxsq ${id === cur ? 'on' : ''}" ${attr}="${id}" title="${name}">${tile}<span class="fx-name">${name}</span></div>`;
  }).join('');
}
function fxPanel(k) {
  const rng = (p, t, min, max, val, unit = '') => `<div><span class="lab">${t} <span id="v-${p}">${val}${unit}</span></span><input type="range" min="${min}" max="${max}" step="1" data-p="${p}" data-num data-unit="${unit}" value="${val}"></div>`;
  const cur = k.fx === 'shine' ? 'soft' : k.fx || '';
  const glow = cur === 'glow' || cur === 'neon', bw = +k.border || 0;
  return `<div class="row fxrow"><div class="fxs">${effectTiles(effectSample(k, k), 'data-fx', cur)}</div></div>
    <div class="fxgrid">
      ${cur === 'liquid'   // 리퀴드는 흐림·그림자 대신 유리 모양 (시안과 같은 세 값)
        ? rng('lqBev', '두께', 8, 40, k.lqBev ?? Math.round(LQ_BEV * 100)) + rng('lqStr', '휘는 세기', 0, 200, k.lqStr ?? Math.round(LQ_STR * 100)) + rng('lqLit', '테두리 빛', 0, 100, k.lqLit ?? Math.round(LQ_LIT * 100)) + rng('lqBlur', '흐림', 0, 40, k.lqBlur ?? 0)
        : rng('blur', '흐림', 0, 40, k.blur ?? 0) + rng('shadow', glow ? '빛 세기' : '그림자', 0, 100, k.shadow ?? 0)}
      ${rng('radius', '둥글기', 0, 50, k.radius ?? 9)}
      ${rng('border', '테두리', 0, 8, bw)}
      ${rng('bgOpacity', '배경 불투명도', 0, 100, k.bgOpacity ?? 100, '%')}
    </div>
    <div class="row"><span class="lab">${glow && bw === 0 ? '빛 색' : '테두리 색'}</span>${colorSquares('borderColor', k.borderColor, { special: 'auto', palette: TEXT_PALETTE })}</div>
`;
}
/// 고른 버튼(또는 서랍 버튼) 한 번에 여러 값 바꾸기 (undefined = 지우기)
function setKeyMany(obj) {
  const pos = S.sel, dw = S.dw;
  edit(cfg => {
    const k = dw ? drawerItem(dw, cfg) : contOf(cfg).keys?.[pos];
    if (!k) return;
    for (const [f, v] of Object.entries(obj)) { if (v === undefined) delete k[f]; else k[f] = v; }
    if (Object.keys(obj).some(f => DECOR_F.includes(f))) setDeckDecor(cfg, k);
  }, { inspector: true });
  if (dw) redrawLibSoon();
}
/// 버튼 효과(DECOR_F)는 버튼판 전체가 같음: 고친 버튼의 효과를 버튼판에 기억 → 모든 버튼에 (새로 놓는 버튼도)
function setDeckDecor(cfg, k) {
  const p = prof(cfg);
  if (!p) return;
  p.decor = {};
  for (const f of DECOR_F) if (k[f] !== undefined) p.decor[f] = clone(k[f]);
}
/// 버튼판에 기억한 효과를 모든 버튼에 입힘. 자동 폴더(멀티뷰 등)는 폴더에 기억해서 만들어지는 버튼에도
function stampDecor(cfg) {
  const p = prof(cfg), d = p?.decor;
  if (!d) return;
  const go = c => {
    for (const k of Object.values(c?.keys || {})) {
      if (!k || typeof k !== 'object') continue;
      for (const f of DECOR_F) { if (d[f] === undefined) delete k[f]; else if (JSON.stringify(k[f]) !== JSON.stringify(d[f])) k[f] = clone(d[f]); }
      if (k.auto) k.decor = clone(d);
      if (k.keys) go(k);
    }
  };
  (p.pages || []).forEach(go);
  if (p.pinned) go({ keys: p.pinned });
}

function bgSquares(path, cur, auto) {
  // 투명은 페이지 배경 이미지가 있을 때만 의미가 있어서 그때만 (이미 투명인 버튼은 보이게 둠)
  return colorSquares(path, cur, { special: auto ? 'auto' : pageBg() || !(cur ?? '') ? 'none' : '', autoTitle: '상태 1과 같게' });
}
/// 저장한 색 (모든 버튼 공용)
const savedColors = () => (S.cfg.settings?.savedColors || []).filter(c => /^#[0-9a-f]{6}$/i.test(c)).map(c => c.toLowerCase());
function setSavedColors(list) {
  edit(cfg => { (cfg.settings ??= {}).savedColors = [...new Set(list)].slice(-24); }, { inspector: false });
  drawInspector(true);
}
/// 버튼 모양 색 칸: 기본 색 + 저장한 색 + (고른 색이 새 색이면 '저장' 칸) + 직접 고르기(무지개, 색이 안 바뀜)
function colorSquares(path, cur, { special = '', palette = PALETTE, autoTitle = '자동' } = {}) {
  cur = (cur ?? '').toLowerCase();
  const saved = savedColors().filter(c => !palette.includes(c));
  const sq = (c, cls = '') => `<button class="bsq ${cls} ${c === cur ? 'on' : ''}" ${c ? `style="--c:${c}"` : ''} data-color="${c}" data-path="${path}" title="${c || (special === 'auto' ? autoTitle : '투명')}"></button>`;
  const lead = special === 'auto' ? sq('', 'auto') : special === 'none' ? sq('', 'none') : '';
  const fresh = /^#[0-9a-f]{6}$/.test(cur) && !palette.includes(cur) && !saved.includes(cur);
  return `<div class="bsqs">${lead}${palette.map(c => sq(c)).join('')}${saved.map(c => sq(c, 'saved')).join('')}${fresh ? `<button class="bsq keep on" style="--c:${cur}" data-savecolor="${cur}" title="이 색 저장"></button>` : ''}<label class="bsq pick" title="직접 고르기"><input type="color" value="${esc(/^#[0-9a-f]{6}$/.test(cur) ? cur : '#262626')}" data-p="${path}"></label></div>`;
}
/// 색 네모 하나: 지금 고른 색을 보여 주고, 누르면 색 고르기 창 (attrs: 안쪽 input의 id·data-p 등)
const hex6 = (c, d) => /^#[0-9a-f]{6}$/i.test(c || '') ? c : d;
const colorBox = (attrs, val, { small = false, hidden = false } = {}) =>
  `<label class="cbox ${small ? 's' : ''}" style="--c:${esc(val)}" ${hidden ? 'hidden' : ''}><input type="color" ${attrs} value="${esc(val)}"></label>`;
// 고르는 동안 네모 색도 바로 바뀌게
document.addEventListener('input', e => { if (e.target.matches?.('.cbox > input[type=color]')) e.target.parentElement.style.setProperty('--c', e.target.value); });
function swatches(path, cur, { auto = false, clear = false, palette = PALETTE } = {}) {
  cur = (cur ?? '').toLowerCase();
  return `<div class="swatches">${auto ? `<button class="sw word ${!cur ? 'on' : ''}" data-color="" data-path="${path}">자동</button>` : ''}${clear ? `<button class="sw word ${!cur ? 'on' : ''}" data-color="" data-path="${path}">투명</button>` : ''}${palette
    .map(c => `<button class="sw ${c === cur ? 'on' : ''}" style="background:${c}" data-color="${c}" data-path="${path}"></button>`).join('')}
    ${colorBox(`data-p="${path}" title="직접 고르기"`, hex6(cur, '#262626'), { small: true })}</div>`;
}

function fieldsHTML(a, path) {
  const def = TYPES[a.type] || TYPES.none;
  const L = S.lib || { out: [], in: [], mons: [], rgb: {} };
  // 다섯째 값: 다른 칸 값에 따라 보이기 (예: { what: ['input'] })
  const defOf = kk => { const f = def.fields.find(x => x[0] === kk); return f ? (f[2] === 'select' ? f[3][0][0] : f[3]) : ''; };
  let h = def.fields.map(([k, label, kind, ph, when]) => {
    if (when && !Object.entries(when).every(([kk, vals]) => vals.includes(String(a[kk] ?? defOf(kk))))) return '';
    const p = `${path}.${k}`, v = a[k];
    if (kind === 'check') return `<label class="check"><input type="checkbox" switch data-p="${p}" ${v || (v === undefined && k === 'showRunning') ? 'checked' : ''}>${label}</label>`;
    if (a.type === 'slider' && kind === 'monitorselect' && !['brightness', 'contrast'].includes(a.target)) return '';
    if (a.type === 'slider' && kind === 'siteselect' && a.target !== 'site') return '';
    if (a.type === 'slider' && kind === 'slotnum' && a.target !== 'mvTile') return '';
    if (a.type === 'mv' && kind === 'slotnum' && !['focus', 'solo', 'mute', 'chat', 'ff', 'reload', 'vol', 'full'].includes(a.cmd)) return '';
    if (a.type === 'mv' && (kind === 'mvvolmode' || kind === 'mvamount') && !['vol', 'volAll'].includes(a.cmd)) return '';
    if (a.type === 'nav' && kind === 'pagenum' && a.to !== 'page') return '';
    if (a.type === 'rgb' && k === 'color' && a.mode !== 'color') return '';
    if (a.type === 'rgb' && k === 'profile' && a.mode !== 'profile') return '';
    let input;
    const opts = (list, cur) => list.map(([val, txt]) => `<option value="${esc(val)}" ${String(cur ?? '') === String(val) ? 'selected' : ''}>${esc(txt)}</option>`).join('');
    const sel = list => `<select class="inp" data-p="${p}">${opts(list, v)}</select>`;
    if (kind === 'textarea') input = `<textarea class="inp" data-p="${p}" placeholder="${esc(ph)}">${esc(v)}</textarea>`;
    else if (kind === 'select') input = sel(a.type === 'slider' && k === 'target' && v !== 'site' ? ph.filter(x => x[0] !== 'site') : ph);
    else if (kind === 'siteselect') input = sel(SITES);
    else if (kind === 'monitorselect') input = sel([['all', '모든 모니터'], ...L.mons.map(m => [m.key, m.name]), ...(v && v !== 'all' && !L.mons.some(m => m.key === v) ? [[v, '연결 안 된 모니터']] : [])]);
    else if (kind === 'profsel') input = sel(S.cfg.profiles.map(x => [x.id, `${devById(x.device)?.name || x.device} · ${x.name}`]));
    else if (kind === 'vdeviceselect') input = sel([['', '이 버튼판'], ...S.cfg.devices.filter(d => d.kind === 'virtual').map(d => [d.id, d.name])]);
    else if (kind === 'profileselect') input = sel((L.rgb?.profiles || []).map(x => [x, x]));
    else if (kind === 'mvvolmode') input = sel([['up', '올리기'], ['down', '내리기'], ['set', '지정한 값으로']]);
    else if (kind === 'hotpreset') input = `<select class="inp" data-preset="${path}.keys">${opts(HOT_PRESETS, '')}</select>`;
    else if (kind === 'rgbcolor') input = `<div class="inline">${colorBox(`data-p="${p}"`, hex6(v, '#ffffff'))}</div>`;
    else if (['number', 'slotnum', 'pagenum', 'mvamount'].includes(kind)) input = `<input class="inp" type="number" min="0" max="60000" data-p="${p}" data-num value="${esc(v ?? (kind === 'slotnum' || kind === 'pagenum' ? 1 : ''))}" placeholder="${esc(ph || '')}">`;
    else {
      const list = kind === 'device' ? 'list="devlist"' : kind === 'indevice' ? 'list="indevlist"' : '';
      input = `<input class="inp" data-p="${p}" value="${esc(v ?? '')}" placeholder="${esc(ph || '')}" spellcheck="false" autocapitalize="off" autocomplete="off" ${list}>`;
      if (kind === 'path' && S.local) input = `<div class="inline">${input}<button class="btn" data-pick="${p}">찾아보기</button></div>`;
      if (kind === 'keys') input = `<div class="inline">${input}<button class="btn" data-rec="${p}">녹화</button></div>`;
    }
    return `<div class="row">${label ? `<span class="lab">${label}</span>` : ''}${input}</div>`;
  }).join('');
  if (def.hint) h += `<div class="hint">${def.hint}</div>`;
  return h;
}

function actionBox(path, types = ALL) {
  const k = selKey();
  const a = getP(k, path) || { type: 'none' };
  let h = `<div class="row"><select class="inp" data-type="${path}">${types.filter(t => !HIDDEN_TYPES.includes(t) || t === a.type).map(t => `<option value="${t}" ${a.type === t ? 'selected' : ''}>${TYPES[t].name}</option>`).join('')}</select></div>`;
  if (a.type === 'macro') {
    a.steps ||= [];
    h += fieldsHTML(a, path);
    h += `<div class="steps">${a.steps.map((s, i) => `
      <div class="step"><div class="head"><span class="num">${i + 1}</span>
        <select class="inp" data-type="${path}.steps.${i}">${STEP.filter(t => !HIDDEN_TYPES.includes(t) || t === s.type).map(t => `<option value="${t}" ${s.type === t ? 'selected' : ''}>${TYPES[t].name}</option>`).join('')}</select>
        <button class="btn" data-step="up" data-path="${path}" data-i="${i}" ${i ? '' : 'disabled'}>${svg('arrow-up')}</button>
        <button class="btn" data-step="down" data-path="${path}" data-i="${i}" ${i < a.steps.length - 1 ? '' : 'disabled'}>${svg('arrow-down')}</button>
        <button class="btn danger" data-step="rm" data-path="${path}" data-i="${i}">${svg('close')}</button></div>
        ${fieldsHTML(s, `${path}.steps.${i}`)}</div>`).join('')}</div>
      <div class="foot" style="margin-top:8px"><button class="btn" data-step="add" data-path="${path}" data-kind="hotkey">동작 추가</button>
        <button class="btn" data-step="add" data-path="${path}" data-kind="delay">기다리기 추가</button></div>
      <div class="hint">위에서부터 차례로 실행 · 멀티 액션 안에 멀티 액션 불가</div>`;
  } else h += fieldsHTML(a, path);
  return h;
}

function defaultAction(t) {
  return clone(({
    command: { type: 'command', command: '', wait: true }, program: { type: 'program', path: '', args: '', hold: 'none', showRunning: true },
    close: { type: 'close', process: '' }, hotkey: { type: 'hotkey', keys: '' }, text: { type: 'text', text: '', mode: 'type' },
    url: { type: 'url', url: '' }, media: { type: 'media', what: 'playpause' }, audioOut: { type: 'audioOut', device: '' }, audioIn: { type: 'audioIn', device: '' },
    mic: { type: 'mic', mode: 'toggle' }, volume: { type: 'volume', mode: 'up', amount: 2 }, slider: { type: 'slider', target: 'output', step: 2 },
    siteVol: { type: 'siteVol', site: 'all', mode: 'up', amount: 5 }, system: { type: 'system', what: 'lock' },
    display: { type: 'display', what: 'brightness', mode: 'up', amount: 5, monitor: 'all' }, rgb: { type: 'rgb', mode: 'color', color: '#ffffff' },
    mv: { type: 'mv', cmd: 'focus', slot: 1 }, sound: { type: 'sound', file: '', volume: 100 }, soundStop: { type: 'soundStop' },
    folder: { type: 'folder' }, nav: { type: 'nav', to: 'next' }, pageIndicator: { type: 'pageIndicator' }, profile: { type: 'profile', profile: profsOf(S.devId)[0]?.id || '' },
    deck: { type: 'deck', device: '' }, macro: { type: 'macro', steps: [], gap: 0 }, delay: { type: 'delay', ms: 500 }, none: { type: 'none' },
    timer: { type: 'timer', start: 'pick', min: 5, sec: 0, again: 'pause' }, stat: { type: 'stat', show: 'all' },
    monitor: { type: 'monitor', what: 'input', input: '15', monitor: S.lib?.mons?.[0]?.key || 'all' }, screen: { type: 'screen', what: 'refresh', cycle: '최대, 144, 60', monitor: 'all' },
    power: { type: 'power', what: 'plan', plan: 'balanced' }, appVol: { type: 'appVol', process: '', mode: 'mute', amount: 10 },
    appOut: { type: 'appOut', process: '', device: '' }, radio: { type: 'radio', what: 'bluetooth', mode: 'toggle' }, tool: { type: 'tool', what: 'ocr' },
  })[t] || { type: 'none' });
}

function resumeKeyEditor(box) {
  const previous = box._effectsReturn;
  box._effectsReturn = null;
  drawInspector();
  box.scrollTop = previous?.scroll || 0;
  $('[data-return]', box)?.focus({ preventScroll: true });
}

function drawInspector(keepScroll) {
  const box = S.dw ? $('.makersheet .dw-insp') : $('.ed .insp');
  if (!box) return;
  const st = keepScroll ? box.scrollTop : 0;
  const k = selKey();
  if (!S.dw) {
    const ed = box.closest('.ed');
    ed.classList.toggle('editing-key', !!k);
    const hint = $('.lib .studio-help', ed);
    if (hint) hint.textContent = placementHint();
    if (!k || box._effectsReturn?.id !== k.id || !S.studioLayout) box._effectsReturn = null;
    if (!k || box._effectsReturn) {
      box.innerHTML = '';
      if (S.studioLayout) {
        const sample = k || keyEntries(contOf()).map(([,v]) => v).find(v => v.image || v.icon);
        const seed = effectSample(sample, prof().decor);
        const cur = seed.fx === 'shine' ? 'soft' : seed.fx || '';
        const back = k ? `<div class="property-head"><button class="return-lib" data-resume>${svg('arrow-left')}버튼 편집으로</button>
          <b class="key-type">${esc(keyName(k))}</b></div>` : '';
        box.innerHTML = `<div class="pane deck-finishes">${back}<h2>전체 버튼 효과</h2><div class="fxs">${effectTiles(seed, 'data-style', cur)}</div></div>`;
        $('[data-resume]', box)?.addEventListener('click', () => resumeKeyEditor(box));
        box.scrollTop = st;
        $$('[data-style]', box).forEach(b => b.onclick = () => edit(cfg => applyPreset(prof(cfg), b.dataset.style)));
      }
      return;
    }
    if (S.panelKey !== k.id) {
      S.panelKey = k.id;
      S.panel = 'look'; S.logicTab = 'press'; S.stateTab = 1; S.fontOpen = false; S.advOpen = false;
    }
  }
  const a = k.action || { type: 'none' };
  const logic = !!k.logic;
  const tabPath = !logic || S.logicTab === 'press' ? 'action' : 'logic.' + S.logicTab;
  const two = !!k.state;
  const stv = S.stateTab === 2 && two;
  const lp = stv ? 'state.' : '';
  const linked = !S.dw && k.src && drawerItem(k.src);
  const act = !S.dw && S.panel !== 'look';
  const device = audioDeviceKey(k);
  const deviceState = ['inputDevice', 'outputDevice'].includes(k.state?.source);
  const stateName = deviceState ? '선택됨' : ({ micMuted:'꺼짐', outputMuted:'음소거', siteMuted:'음소거', appRunning:'실행 중', toggle:'켜짐' }[k.state?.source] || '활성');
  const colors = two ? `<div class="state-pair">
    ${[1,2].map(n => {
      const path = n === 1 ? 'color' : 'state.color';
      const name = n === 1 ? '기본' : stateName;
      const color = hex6(getP(k, path), hex6(k.color, '#262626'));
      return `<div class="state-cell ${n === S.stateTab ? 'chosen' : ''}">
        <button data-st="${n}" aria-pressed="${n === S.stateTab}" aria-label="상태 ${n} ${name} 미리보기"><small>${n}</small> ${name}</button>
        ${colorBox(`data-p="${path}" aria-label="상태 ${n} 배경색" title="${name} 배경색"`, color)}
      </div>`;
    }).join('')}</div>` : '';
  const ringColor = hex6(k.deviceRingColor, '#4da3ff');
  const ringField = device ? `<div class="device-ring">
    <span>선택 장치 테두리</span>
    <label style="--rim:${ringColor}"><span>${ringColor.toUpperCase()}</span>
      <input type="color" aria-label="선택 장치 테두리 색" data-p="deviceRingColor" value="${ringColor}"></label>
    <button data-ring-reset title="기본 파란색으로" aria-label="테두리 색 초기화">${svg('refresh')}</button>
  </div>` : '';
  const lookHead = `
    <div class="ihead">
      <div class="ibox pan" data-imgdrop><div id="pv"></div><button class="menu-btn" data-iconmenu aria-label="아이콘·이미지" title="아이콘·이미지">${svg('image')}</button></div>
      <div class="name-block">
        <div class="inline">
          ${S.dw || !linked ? `<input class="inp" aria-label="버튼 이름" data-p="${lp}label" maxlength="40" value="${esc(getP(k, lp + 'label') ?? '')}" placeholder="${stv ? '기본 이름 사용' : '버튼 이름'}">` : `<b>${esc(keyName(k))}</b>`}
          ${!act ? `<button class="btn tog ${S.fontOpen ? 'on' : ''}" data-font title="글자" aria-expanded="${!!S.fontOpen}">글자</button>` : ''}
        </div>
        ${two ? colors : `<label class="single-tint">배경색 ${colorBox('data-p="color" aria-label="배경색"', hex6(k.color, '#262626'))}</label>`}
      </div>
    </div>
    ${ringField}`;
  const fontOptions = `${!act && S.fontOpen ? `<div class="row">
          <div class="row"><span class="lab">위치</span><select class="inp" data-p="labelPos">${[['below', '아이콘 아래'], ['top', '위'], ['middle', '가운데'], ['bottom', '아래'], ['free', '직접']].map(([v, t]) => `<option value="${v}" ${(k.labelPos || 'below') === v ? 'selected' : ''}>${t}</option>`).join('')}</select></div>
          <div class="row" style="margin-top:8px"><span class="lab">글자색</span>${colorSquares('labelColor', k.labelColor, { special: 'auto', palette: TEXT_PALETTE })}</div>
          <label class="check"><input type="checkbox" data-p="hideLabel" ${k.hideLabel ? 'checked' : ''}>이름 숨기기</label></div>` : ''}
`;
  const stateRules = two && (S.dw || (act && !linked)) ? `<h3>상태 2로 바뀌는 조건</h3>
      <div class="row"><select class="inp" data-src>${SOURCES.slice(1).map(([v, t]) => `<option value="${v}" ${k.state.source === v ? 'selected' : ''}>${t}</option>`).join('')}</select></div>
      ${['outputDevice', 'inputDevice'].includes(k.state.source) ? `<div class="row"><span class="lab">장치 이름</span><input class="inp" data-p="state.device" list="${k.state.source === 'inputDevice' ? 'indevlist' : 'devlist'}" value="${esc(k.state.device || '')}"></div>` : ''}
      ${k.state.source === 'appRunning' ? `<div class="row"><span class="lab">프로그램 이름</span><input class="inp" data-p="state.process" value="${esc(k.state.process || '')}" placeholder="obs64"></div>` : ''}
      ${k.state.source === 'siteMuted' ? `<div class="row"><span class="lab">사이트</span><select class="inp" data-p="state.site">${SITES.map(([v, t]) => `<option value="${v}" ${(k.state.site || 'all') === v ? 'selected' : ''}>${t}</option>`).join('')}</select></div>` : ''}
      ${['mvFocus', 'mvSolo', 'mvMuted'].includes(k.state.source) && a.type !== 'mv' ? `<div class="row"><span class="lab">멀티뷰 칸 번호</span><input class="inp" type="number" min="1" data-p="state.slot" data-num value="${esc(k.state.slot || 1)}"></div>` : ''}
      <h3>상태 2에서 누르면</h3>
      <div class="row"><select class="inp" data-altmode><option value="same" ${k.state.action ? '' : 'selected'}>상태 1과 같은 동작</option><option value="other" ${k.state.action ? 'selected' : ''}>다른 동작</option></select></div>
      ${k.state.action ? actionBox('state.action', ALL.filter(t => !['folder', 'macro'].includes(t)).concat(['macro'])) : ''}
      <div class="foot"><button class="btn danger" data-nostate>상태 2 삭제</button></div>` : '';
  const imageBlock = `
    ${!act && (k.image || (stv && k.state.image)) ? `<div class="row"><span class="lab">맞추기</span><select class="inp" data-p="imageFit"><option value="cover" ${k.imageFit === 'cover' ? 'selected' : ''}>버튼에 꽉 채우기</option><option value="contain" ${k.imageFit !== 'cover' ? 'selected' : ''}>아이콘 자리에 작게</option></select></div>
      <div class="row imgz"><span class="lab">크기 <span id="v-imageZoom">${Math.max(k.imageFit === 'cover' ? 100 : IMG_ZMIN, +k.imageZoom || 100)}%</span></span><input type="range" min="${k.imageFit === 'cover' ? 100 : IMG_ZMIN}" max="${IMG_ZMAX}" step="5" data-p="imageZoom" data-num data-unit="%" value="${Math.max(k.imageFit === 'cover' ? 100 : IMG_ZMIN, +k.imageZoom || 100)}"></div>
      ` : ''}`;
  const head = S.dw ? '' : `<div class="property-head">
    <button class="return-lib" data-return>${svg('arrow-left')}${narrow() ? '버튼판' : S.studioLayout ? '전체 효과' : '동작 목록'}</button>
    <b class="key-type">${esc(TYPES[a.type]?.name || '버튼')}</b>
    <button class="more-key" data-keymenu aria-label="버튼 메뉴">더보기 ${svg('arrow-down')}</button>
    </div>
    <div class="studio-tabs" data-side="${act ? 0 : 1}">
      <button data-panel="action" aria-pressed="${act}">동작</button><button data-panel="look" aria-pressed="${!act}">꾸미기</button>
    </div>
    ${linked && act ? `<div class="linked-note">저장한 버튼과 동작이 연결되어 있어요.<button data-k="dwedit">원본 편집</button><button data-unlink>연결 해제</button></div>` : ''}
    ${isFolderKey(k) ? '<button class="btn enter-folder" data-enter>폴더 열기 →</button>' : ''}`;
  box.innerHTML = `<div class="pane">
    ${head}
    <div class="property-body">
    <div class="identity">${lookHead}</div>
    ${!act ? `<div class="look-options">
      <div class="row"><span class="lab">${two ? (stv ? stateName : '기본') + ' 배경색' : '배경색'}</span>${bgSquares(lp + 'color', getP(k, lp + 'color') ?? '', stv)}</div>
      ${fontOptions}
      ${(stv && k.state.image) || k.image ? imageBlock : `<div class="row"><span class="lab">아이콘 색</span>${colorSquares('iconColor', k.iconColor, { special: 'auto', palette: TEXT_PALETTE })}</div>`}
      ${S.dw ? fxPanel(k) : `<details class="finish-panel" ${S.finishOpen !== false ? 'open' : ''}><summary>전체 버튼 효과 <span>${esc(FX_LIST.find(([id]) => id === (k.fx || ''))?.[1] || '기본')}</span></summary>${S.finishOpen !== false ? fxPanel(k) : ''}</details>`}
    </div>` : ''}
    ${S.dw || (act && !linked) ? `<section class="action-fields ${two ? 'paired' : ''}"><div class="base-rule">
      <h3>${two ? '기본 동작' : '버튼을 누르면'}</h3>
      ${logic ? `<div class="tabs2">${[['press','누르기'],['double','두 번 누르기'],['hold','길게 누르기']].map(([v,t]) => `<button class="${S.logicTab === v ? 'on' : ''}" data-lt="${v}">${t}</button>`).join('')}</div>` : ''}
      ${actionBox(tabPath, logic && S.logicTab !== 'press' ? ALL.filter(t => !['folder','slider'].includes(t)) : ALL)}
      ${!logic && !NO_REPEAT.includes(a.type) ? `<label class="check"><input type="checkbox" data-p="repeat" ${k.repeat ? 'checked' : ''}>누르고 있으면 반복 실행</label>` : ''}
      <div class="foot">
        ${two ? '' : '<button class="btn" data-addstate>＋ 상태 추가</button>'}
        <button class="btn" data-logic>${logic ? '추가 제스처 끄기' : '두 번·길게 누르기'}</button>
      </div></div>
      ${two ? `<div class="alternate-rule">${stateRules}</div>` : ''}
    </section>` : ''}
    </div>
    <datalist id="devlist">${(S.lib?.out || []).map(n => `<option value="${esc(n)}">${n.startsWith('{') ? esc(devShort(n)) : ''}</option>`).join('')}</datalist>
    <datalist id="indevlist">${(S.lib?.in || []).map(n => `<option value="${esc(n)}">${n.startsWith('{') ? esc(devShort(n, 'in')) : ''}</option>`).join('')}</datalist>
  </div>`;
  box.scrollTop = st;
  refreshPreview();
  bindInspector(box.firstElementChild, k);
  if (S.dw) return;
  if (!keepScroll) studioMotion(box.firstElementChild, narrow() ? 0 : 12, narrow() ? 10 : 0);
  $('[data-return]', box).onclick = () => {
    if (S.studioLayout) {
      box._effectsReturn = { id: k.id, scroll: box.scrollTop };
      drawInspector();
      studioMotion(box.firstElementChild, -12);
      $('[data-resume]', box)?.focus({ preventScroll: true });
      return;
    }
    S.sel = null; S.panelKey = null;
    $$('.ed .selk').forEach(n => n.classList.remove('selk'));
    drawInspector(); studioMotion($('.ed .lib'), -10);
    if (narrow()) $('.ed').scrollTo({top:0, behavior: motionScroll()});
  };
  $('[data-keymenu]', box).onclick = e => keyMenu(menuPoint(e.currentTarget), S.sel);
  $('[data-enter]', box)?.addEventListener('click', () => {
    S.folders.push(k.id); S.sel = null; S.sub = 0; renderEditor();
  });
  $('details.finish-panel', box)?.addEventListener('toggle', e => {
    const panel = e.currentTarget;
    if (!panel.isConnected) return;
    S.finishOpen = panel.open;
    if (panel.open && !$('.fxrow', panel)) panel.insertAdjacentHTML('beforeend', fxPanel(k));
  });
  $$('[data-panel]', box).forEach(b => b.onclick = () => {
    if (b.dataset.panel === S.panel) return;
    S.panel = b.dataset.panel; drawInspector(true); box.scrollTop = 0;
    const active = $('.studio-tabs [aria-pressed=true]', box);
    active?.focus({preventScroll:true});
    if (active && !matchMedia('(prefers-reduced-motion: reduce)').matches)
      active.animate([{backgroundColor:'#ffae6133'},{backgroundColor:'var(--bg4)'}],{duration:240});
    studioMotion($('.action-fields, .look-options', box), S.panel === 'look' ? 12 : -12);
  });
}

function bindInspector(m, k) {
  const redraw = () => drawInspector(true);
  m.addEventListener('click', e => {
    const f = e.target.closest('[data-fx]');
    if (f) { e.stopPropagation(); e.preventDefault(); return setKeyMany(FX_PRESET[f.dataset.fx] || {}); }
  }, true);
  // 저장한 색: 오른쪽 클릭(폰은 꾹)으로 지우기
  m.addEventListener('contextmenu', e => {
    const b = e.target.closest('.bsq.saved');
    if (!b) return;
    e.preventDefault();
    ctxMenu(e, [['이 색 지우기', () => setSavedColors(savedColors().filter(c => c !== b.dataset.color))]]);
  });
  m.addEventListener('input', e => {
    const el = e.target, p = el.dataset.p;
    if (!p) return;
    const v = el.type === 'checkbox' ? el.checked : el.hasAttribute('data-num') ? (parseInt(el.value) || 0) : el.value;
    setKey(p, el.type === 'text' && v === '' && p.startsWith('state.') ? undefined : v);
    if (p === 'action.device' && k.state) {
      const field = $('[data-p="state.device"]', m);
      if (field) field.value = k.state.device || '';
    }
    if (el.type === 'color') {
      const rim = el.closest('.device-ring label');
      if (rim) {
        rim.style.setProperty('--rim', v);
        $('span', rim).textContent = v.toUpperCase();
        if ($('#pv .key', m) && !$('#pv .curk', m)) $('#pv .key', m).insertAdjacentHTML('beforeend', `<span class="curk" style="--device-ring:${v}"></span>`);
      }
      $$(`.sw[data-path="${p}"], .bsq[data-path="${p}"]`, m).forEach(s => s.classList.remove('on'));
    }
    const vl = $(`#v-${p}`, m);
    if (vl && el.type === 'range') vl.textContent = el.value + (el.dataset.unit || '');
    const lab = { bgOpacity: '#v-bo', iconSize: '#v-is', labelSize: '#v-ls', imageOpacity: '#v-io', imageZoom: '#v-iz', imageX: '#v-ix', imageY: '#v-iy' }[p];
    const le = lab && $(lab, m); if (le) le.textContent = el.value + (p === 'imageX' || p === 'imageY' ? '' : '%');
  });
  m.addEventListener('change', e => {
    const el = e.target;
    if (el.type === 'color' && el.closest('.bsq.pick, .name-block')) {
      if (el.dataset.p === 'color' || el.dataset.p === 'state.color') S.stateTab = el.dataset.p === 'state.color' ? 2 : 1;
      return redraw();
    }
    if (el.dataset.p && (el.tagName === 'SELECT' || el.type === 'checkbox')) {
      const v = el.type === 'checkbox' ? el.checked : el.value;
      const re = /\.(target|cmd|to|mode|what|show)$/.test(el.dataset.p);
      setKey(el.dataset.p, v, re);
      // 조명 색 지정: 키 배경도 그 색
      if (el.dataset.p.endsWith('.color') && getP(selKey(), el.dataset.p.replace(/\.color$/, '.type')) === 'rgb') setKey('color', v);
    }
    if (el.dataset.preset && el.value) { setKey(el.dataset.preset, el.value, true); }
    if (el.dataset.type) {
      const t = el.value, path = el.dataset.type;
      setKey(path, defaultAction(t), true);
      if (path === 'action' && !selKey().label && TYPES[t]) { /* 제목은 그대로 비워 둠 (정품처럼) */ }
      if (path === 'action' && t === 'folder') setKey('keys', selKey().keys || {}, true);
    }
    if (el.hasAttribute('data-src')) setKey('state.source', el.value, true);
    if (el.hasAttribute('data-altmode')) setKey('state.action', el.value === 'other' ? defaultAction(k.action?.type || 'hotkey') : undefined, true);
  });
  m.addEventListener('click', async e => {
    const t = e.target.closest('button');
    if (!t) return;
    if (t.dataset.st) {
      if (+t.dataset.st === S.stateTab) return;
      S.stateTab = +t.dataset.st; redraw();
      studioMotion($('.makersheet #pv') || $('#pv'), S.stateTab === 2 ? 6 : -6);
      ($('.makersheet .state-cell.chosen button') || $('.state-cell.chosen button'))?.focus({preventScroll:true});
      return;
    }
    if (t.hasAttribute('data-ring-reset')) return setKey('deviceRingColor', undefined, true);
    if (t.dataset.lt) { S.logicTab = t.dataset.lt; return redraw(); }
    if (t.hasAttribute('data-font')) { S.fontOpen = !S.fontOpen; return redraw(); }
    if (t.hasAttribute('data-delkey')) return delKeyAt(S.sel);
    if (t.dataset.k === 'dwedit') return openMaker(selKey()?.src);
    if (t.dataset.var) {
      // 이름 칸의 커서 자리에 값 넣기
      const inp = $(`input[data-p="${t.dataset.lp}"]`, m);
      const s = inp.selectionStart ?? inp.value.length, en = inp.selectionEnd ?? s;
      inp.value = inp.value.slice(0, s) + t.dataset.var + inp.value.slice(en);
      inp.dispatchEvent(new Event('input', { bubbles: true }));
      inp.focus(); inp.setSelectionRange(s + t.dataset.var.length, s + t.dataset.var.length);
      return;
    }
    if (t.dataset.img === 'reset') { setKey('imageZoom', undefined); setKey('imageX', undefined); setKey('imageY', undefined, true); return; }
    if (t.dataset.k === 'drawer') return keyToDrawer(S.sel);
    if (t.hasAttribute('data-unlink')) { setKeyRaw('src', undefined); toast('연결 해제됨'); return; }
    if (t.dataset.tog) return setKey(t.dataset.tog, !selKey()[t.dataset.tog], true);
    if (t.dataset.icon !== undefined) {
      setKey(t.dataset.path, t.dataset.icon);
      if (t.dataset.path === 'icon') setKey('image', '');
      $$(`.picker button[data-path="${t.dataset.path}"]`, m).forEach(b => b.classList.toggle('on', b === t));
      return;
    }
    if (t.dataset.savecolor) { setSavedColors([...savedColors(), t.dataset.savecolor]); toast('색 저장됨'); return; }
    if (t.dataset.color !== undefined) {
      setKey(t.dataset.path, t.dataset.path === 'state.color' && t.dataset.color === '' ? undefined : t.dataset.color);
      const tint = $(`.name-block [data-p="${t.dataset.path}"]`, m);
      if (tint) {
        tint.value = hex6(t.dataset.color, t.dataset.path === 'state.color' ? hex6(k.color, '#262626') : '#262626');
        tint.parentElement.style.setProperty('--c', tint.value);
      }
      $$(`.sw[data-path="${t.dataset.path}"], .bsq[data-path="${t.dataset.path}"]`, m).forEach(b => b.classList.toggle('on', b === t));
      return;
    }
    if (t.hasAttribute('data-iconmenu')) return iconMenu(t);
    if (t.dataset.k === 'copy') { S.clip = clone(selKey()); return toast('복사됨'); }
    if (t.dataset.k === 'export') return exportKey(selKey());
    if (t.dataset.k === 'del') {
      const kk = selKey();
      if (isFolderKey(kk) && Object.keys(kk.keys || {}).length && !confirm(`'${kk.label || '폴더'}' 폴더와 안의 키를 모두 삭제하시겠습니까?`)) return;
      const pos = S.sel;
      edit(cfg => delete contOf(cfg).keys[pos]);
      return;
    }
    if (t.hasAttribute('data-addstate')) {
      S.stateTab = 2;
      const device = audioDeviceKey(k);
      const source = device ? k.action.type === 'audioOut' ? 'outputDevice' : 'inputDevice' : 'toggle';
      return setKey('state', { source, ...(device ? { device: k.action.device } : {}), color:'#2c4f7c', icon:'', label:'' }, true);
    }
    if (t.hasAttribute('data-nostate')) {
      if (!confirm('상태 2의 색상과 전환 설정을 삭제할까요?')) return;
      S.stateTab = 1; return setKey('state', undefined, true);
    }
    if (t.hasAttribute('data-logic')) { setKey('logic', selKey().logic ? undefined : { double: { type: 'none' }, hold: { type: 'none' } }, true); S.logicTab = 'press'; return; }
    if (t.dataset.step) {
      const kk = clone(selKey()), steps = getP(kk, t.dataset.path).steps, i = +t.dataset.i;
      if (t.dataset.step === 'add') steps.push(defaultAction(t.dataset.kind));
      if (t.dataset.step === 'rm') steps.splice(i, 1);
      if (t.dataset.step === 'up') [steps[i - 1], steps[i]] = [steps[i], steps[i - 1]];
      if (t.dataset.step === 'down') [steps[i + 1], steps[i]] = [steps[i], steps[i + 1]];
      return setKey(t.dataset.path + '.steps', steps, true);
    }
    if (t.dataset.pick) {
      t.disabled = true;
      try { const r = await api('/api/pick-file', {}); if (r.path) setKey(t.dataset.pick, r.path, true); }
      catch (err) { toast(err.message, true); } finally { t.disabled = false; }
      return;
    }
    if (t.dataset.rec) return startRecording(t, $(`[data-p="${t.dataset.rec}"]`, m));
  });
  bindImagePan($('.ibox.pan', m));
  bindLabelDrag($('.ibox', m));
  // 미리보기에 이미지 끌어다 놓기
  const drop = $('[data-imgdrop]', m);
  if (drop) {
    drop.addEventListener('dragover', e => { if (hasImageDrag(e.dataTransfer)) { e.preventDefault(); drop.classList.add('over'); } });
    drop.addEventListener('dragleave', () => drop.classList.remove('over'));
    drop.addEventListener('drop', async e => {
      e.preventDefault(); drop.classList.remove('over');
      try { const url = await imageFromTransfer(e.dataTransfer); if (url) setImageOnSel(url); else toast('이미지 파일 아님', true); }
      catch (err) { toast(err.message, true); }
    });
  }
}

/// 미리보기 버튼에서 이미지를 끌어 옮기고(위치), 테두리 모서리를 끌거나 두 손가락으로 키우기(크기). 두 번 클릭 = 원래대로
const IMG_ZMIN = 20, IMG_ZMAX = 500;   // 버튼 그림 크기 (%)
function bindImagePan(box) {
  if (!box) return;
  const pv = $('#pv', box);
  const cur = () => picAdj(selKey() || {}, !!$('.ico img', pv));
  const clamp = (v, a, b) => Math.max(a, Math.min(b, v));
  let v = null, raf = 0;
  // 미리보기는 바로, 실제 버튼·저장은 한 프레임에 한 번
  // 꽉 채우기 그림: 버튼을 항상 다 덮도록 (100% 아래로 줄이거나, 끝이 버튼 안으로 들어오게 옮길 수 없음)
  // 보통 그림·아이콘: 그림 가운데가 버튼 가장자리까지, 크게 키운 그림은 그림 끝이 버튼 끝에 닿을 때까지 옮길 수 있음
  const lim = () => {
    const r = n => Math.round(n * 10) / 10;
    const k0 = $('.key', pv);
    if (k0 && !k0.classList.contains('cover')) {
      const im = $('.ico img, .ico svg', k0);
      if (!im || !im.offsetWidth) return;
      const W = k0.offsetWidth, H = k0.offsetHeight, w = im.offsetWidth, h = im.offsetHeight || w;
      const mx = Math.max(W / w / 2, Math.abs(v.z / 100 - W / w) / 2) * 100, my = Math.max(H / h / 2, Math.abs(v.z / 100 - H / h) / 2) * 100;
      v.x = r(clamp(v.x, -mx, mx)); v.y = r(clamp(v.y, -my, my));
      return;
    }
    const key = $('.key.cover', pv), img = key && $('.ico img', key);
    if (!img || !img.naturalWidth) return;
    const W = key.offsetWidth, H = key.offsetHeight, s = Math.max(W / img.naturalWidth, H / img.naturalHeight);
    v.z = Math.max(100, v.z);
    const mx = (img.naturalWidth * s * v.z / 100 / W - 1) * 50, my = (img.naturalHeight * s * v.z / 100 / H - 1) * 50;
    v.x = r(clamp(v.x, -mx, mx)); v.y = r(clamp(v.y, -my, my));
  };
  const show = () => {
    lim();
    const key = $('.key', pv);
    const zr = $('[data-p=imageZoom]'); if (zr) { zr.value = v.z; const zl = $('#v-imageZoom'); if (zl) zl.textContent = Math.round(v.z) + '%'; }
    if (key) { key.style.setProperty('--iz', v.z / 100); key.style.setProperty('--ix', v.x + '%'); key.style.setProperty('--iy', v.y + '%'); key.style.setProperty('--ixn', v.x); key.style.setProperty('--iyn', v.y); }
    imgFrame();
    if (raf) return;
    raf = requestAnimationFrame(() => {
      raf = 0;
      const pos = S.sel, dw = S.dw, w = { ...v };
      edit(cfg => {
        const k = dw ? drawerItem(dw, cfg) : contOf(cfg).keys?.[pos];
        if (!k) return;
        if (!k.image && !k.state?.image) delete k.imageFit;   // 이제부터는 아이콘에 직접 준 값
        for (const [p, n, d] of [['imageZoom', w.z, 100], ['imageX', w.x, 0], ['imageY', w.y, 0]]) { if (n === d) delete k[p]; else k[p] = n; }
        propagate(cfg, k, dw);
      }, { inspector: false });
    });
  };
  const pts = new Map();
  let start = null;
  box.addEventListener('pointerdown', e => {
    if (e.target.closest('.menu-btn, .lbl') || e.button > 0) return;
    e.preventDefault();
    box.setPointerCapture(e.pointerId);
    pts.set(e.pointerId, { x: e.clientX, y: e.clientY });
    v = cur();
    // 테두리 모서리: 그림 가운데에서 멀어지는 만큼 크게
    if (e.target.closest('.ifh')) {
      const r = $('.ifr', box).getBoundingClientRect(), cx = r.left + r.width / 2, cy = r.top + r.height / 2;
      start = { v: { ...v }, pts: new Map([[e.pointerId, { x: e.clientX, y: e.clientY }]]), rs: { cx, cy, d0: Math.max(8, Math.hypot(e.clientX - cx, e.clientY - cy)) } };
      box.classList.add('panning', 'sizing');
      return;
    }
    const img = $('.ico img, .ico svg', pv);
    start = { v: { ...v }, pts: new Map([...pts].map(([i, p]) => [i, { ...p }])), w: img?.offsetWidth || 96, h: img?.offsetHeight || 96 };
    // 자석: 가운데·가장자리·원래 자리에 살짝 달라붙음 (글씨 끌기와 같은 안내선)
    const key = $('.key', pv);
    if (img && key) {
      const kr = key.getBoundingClientRect(), ir = img.getBoundingClientRect(), sc = kr.width / (key.offsetWidth || kr.width);
      const ux = start.w * sc, uy = start.h * sc;
      const cv = key.classList.contains('cover');   // 꽉 채우기는 칸이 안 움직이므로 칸 가운데가 곧 기준점
      start.snap = { kr, ux, uy, bx: ir.left + ir.width / 2 - kr.left - (cv ? 0 : v.x / 100 * ux), by: ir.top + ir.height / 2 - kr.top - (cv ? 0 : v.y / 100 * uy) };
      const gx = document.createElement('span'), gy = document.createElement('span');
      gx.className = 'lguide v'; gy.className = 'lguide h';
      key.append(gx, gy);
      start.guides = [gx, gy];
    }
    box.classList.add('panning');
  });
  box.addEventListener('pointermove', e => {
    if (!start || !pts.has(e.pointerId)) return;
    pts.set(e.pointerId, { x: e.clientX, y: e.clientY });
    if (start.rs) { const R = start.rs; v.z = clamp(Math.round(start.v.z * Math.hypot(e.clientX - R.cx, e.clientY - R.cy) / R.d0), IMG_ZMIN, IMG_ZMAX); return show(); }
    const ids = [...pts.keys()];
    if (ids.length >= 2 && start.pts.size >= 2) {
      const d = m => Math.hypot(m.get(ids[0]).x - m.get(ids[1]).x, m.get(ids[0]).y - m.get(ids[1]).y);
      v.z = clamp(Math.round(start.v.z * d(pts) / Math.max(1, d(start.pts))), IMG_ZMIN, IMG_ZMAX);
    } else {
      const s0 = start.pts.get(e.pointerId);
      if (!s0) return;
      // 끝은 show()의 lim()이 버튼 크기에 맞춰 막음
      const rx = start.v.x + (e.clientX - s0.x) / start.w * 100;
      const ry = start.v.y + (e.clientY - s0.y) / start.h * 100;
      v.x = Math.round(rx); v.y = Math.round(ry);
      const S2 = start.snap;
      if (S2) {
        const SNAP = 4, W = S2.kr.width, H = S2.kr.height, hw = S2.ux * v.z / 200, hh = S2.uy * v.z / 200;
        const pick = (c, ts) => { for (const t of ts) if (Math.abs(c - t) <= SNAP) return t; return null; };
        const tsX = [W / 2, S2.bx], tsY = [H / 2, S2.by];
        if (hw * 2 < W * .8) tsX.push(W * .06 + hw, W - W * .06 - hw);
        if (hh * 2 < H * .8) tsY.push(H * .07 + hh, H - H * .07 - hh);
        const cx = S2.bx + rx / 100 * S2.ux, cy = S2.by + ry / 100 * S2.uy;
        const tx = pick(cx, tsX), ty = pick(cy, tsY);
        const r1 = n => Math.round(n * 10) / 10;
        if (tx !== null) v.x = r1((tx - S2.bx) / S2.ux * 100);
        if (ty !== null) v.y = r1((ty - S2.by) / S2.uy * 100);
        const [gx, gy] = start.guides;
        gx.classList.toggle('on', tx !== null); gx.style.left = (tx ?? 0) / W * 100 + '%';
        gy.classList.toggle('on', ty !== null); gy.style.top = (ty ?? 0) / H * 100 + '%';
      }
    }
    show();
  });
  const up = e => {
    pts.delete(e.pointerId);
    if (pts.size) { v = cur(); start.v = { ...v }; start.pts = new Map([...pts].map(([i, p]) => [i, { ...p }])); return; }
    start?.guides?.forEach(g => g.remove());
    start = null; box.classList.remove('panning', 'sizing');
  };
  box.addEventListener('pointerup', up);
  box.addEventListener('pointercancel', up);
  box.addEventListener('dblclick', e => {
    if (e.target.closest('.menu-btn')) return;
    v = { z: 100, x: 0, y: 0 };
    $('.key', pv)?.classList.add('panreset');
    show();
    setTimeout(() => { $('.key', pv)?.classList.remove('panreset'); imgFrame(); }, 260);
  });
}

/// 미리보기의 글씨를 끌어 아무 데나 놓기. 상하좌우 가장자리·가운데에는 살짝(3px 안) 달라붙음
function bindLabelDrag(box) {
  if (!box) return;
  box.addEventListener('pointerdown', e => {
    const lbl = e.target.closest('.lbl');
    if (!lbl || e.button > 0) return;
    e.preventDefault();
    const key = lbl.closest('.key'), kr = key.getBoundingClientRect(), lr = lbl.getBoundingClientRect();
    const W = kr.width, H = kr.height, SNAP = 3;
    const padX = W * .06, padY = H * .07;
    const lw = Math.min(lr.width, W * .88), lh = lr.height;
    let cx = lr.left + lr.width / 2 - kr.left, cy = lr.top + lr.height / 2 - kr.top;
    const sx = e.clientX, sy = e.clientY, cx0 = cx, cy0 = cy;
    const gx = document.createElement('span'), gy = document.createElement('span');
    gx.className = 'lguide v'; gy.className = 'lguide h';
    key.append(gx, gy);
    // 끄는 동안은 자유 위치로 그림
    key.classList.remove('lp-top', 'lp-middle', 'lp-bottom'); key.classList.add('lp-free', 'lbldrag');
    const place = () => { key.style.setProperty('--lx', (cx / W * 100) + '%'); key.style.setProperty('--ly', (cy / H * 100) + '%'); };
    place();
    lbl.setPointerCapture(e.pointerId);
    let moved = false;
    const snap = (v, targets) => { for (const t of targets) if (Math.abs(v - t) <= SNAP) return t; return null; };
    const mv = ev => {
      const dx = ev.clientX - sx, dy = ev.clientY - sy;
      if (Math.abs(dx) + Math.abs(dy) > 3) moved = true;
      let x = Math.max(lw / 2, Math.min(W - lw / 2, cx0 + dx));
      let y = Math.max(lh / 2, Math.min(H - lh / 2, cy0 + dy));
      const tx = snap(x, [padX + lw / 2, W / 2, W - padX - lw / 2]);
      const ty = snap(y, [padY + lh / 2, H / 2, H - padY - lh / 2]);
      if (tx !== null) x = tx;
      if (ty !== null) y = ty;
      gx.classList.toggle('on', tx !== null); gx.style.left = x + 'px';
      gy.classList.toggle('on', ty !== null); gy.style.top = y + 'px';
      cx = x; cy = y;
      place();
    };
    const up = () => {
      lbl.removeEventListener('pointermove', mv); lbl.removeEventListener('pointerup', up); lbl.removeEventListener('pointercancel', up);
      key.classList.remove('lbldrag'); gx.remove(); gy.remove();
      if (!moved) return refreshPreview();
      const r1 = v => Math.round(v);
      const X = r1(cx / W * 100), Y = r1(cy / H * 100);
      const pos = S.sel, dw = S.dw;
      edit(cfg => {
        const k = dw ? drawerItem(dw, cfg) : contOf(cfg).keys?.[pos];
        if (!k) return;
        k.labelPos = 'free'; k.labelX = X; k.labelY = Y;
        propagate(cfg, k, dw);
      }, { inspector: true });
    };
    lbl.addEventListener('pointermove', mv); lbl.addEventListener('pointerup', up); lbl.addEventListener('pointercancel', up);
  });
}

function iconMenu(btn) {
  const k = selKey(), stv = S.stateTab === 2 && !!k.state;
  const r = btn.getBoundingClientRect();
  ctxMenu({ clientX: r.left, clientY: r.bottom + 4 }, [
    ['아이콘 고르기…', () => iconPop(stv ? 'state.icon' : 'icon')],
    ['파일에서 이미지…', () => pickFile('image/*', async f => { try { const res = await api('/api/icon', { data: await shrinkImage(f) }); if (stv) setKey('state.image', res.url, true); else setImageOnSel(res.url); } catch (err) { toast(err.message, true); } })],
    ['이미지 빼기', () => setKey(stv ? 'state.image' : 'image', '', true), !(stv ? k.state.image : k.image)],
    ['아이콘 없음', () => setKey(stv ? 'state.icon' : 'icon', '', true)],
  ]);
}
function iconPop(path) {
  const o = sheet(`<div class="pane"><h2>아이콘<span class="sp"></span><button class="tool" data-x>${svg('close')}</button></h2>${iconPicker(path, getP(selKey(), path) || '')}</div>`);
  o.addEventListener('click', e => {
    const t = e.target.closest('button');
    if (!t) return;
    if (t.hasAttribute('data-x')) return o.remove();
    if (t.dataset.icon !== undefined) { setKey(path, t.dataset.icon, true); if (path === 'icon') setKey('image', '', true); o.remove(); }
  });
}

// 단축키 녹화
let recording = null;
const CODE = { ArrowLeft: 'left', ArrowRight: 'right', ArrowUp: 'up', ArrowDown: 'down', Enter: 'enter', NumpadEnter: 'enter',
  Escape: 'esc', Tab: 'tab', Space: 'space', Backspace: 'backspace', Delete: 'delete', Insert: 'insert', Home: 'home', End: 'end',
  PageUp: 'pageup', PageDown: 'pagedown', Minus: 'minus', Equal: 'equal', Comma: 'comma', Period: 'period', Slash: 'slash',
  Backslash: 'backslash', Semicolon: 'semicolon', Quote: 'quote', Backquote: 'backquote', BracketLeft: 'bracketleft',
  BracketRight: 'bracketright', PrintScreen: 'printscreen', Pause: 'pause', CapsLock: 'capslock', ContextMenu: 'menu',
  NumpadAdd: 'numadd', NumpadSubtract: 'numsub', NumpadMultiply: 'nummul', NumpadDivide: 'numdiv', NumpadDecimal: 'numdot',
  MediaPlayPause: 'playpause', MediaTrackNext: 'nexttrack', MediaTrackPrevious: 'prevtrack', AudioVolumeUp: 'volumeup',
  AudioVolumeDown: 'volumedown', AudioVolumeMute: 'volumemute', Lang1: 'hangul', Lang2: 'hanja' };
function codeName(code) {
  if (/^Key[A-Z]$/.test(code)) return code.slice(3).toLowerCase();
  if (/^Digit\d$/.test(code)) return code.slice(5);
  if (/^F\d{1,2}$/.test(code)) return code.toLowerCase();
  if (/^Numpad\d$/.test(code)) return 'num' + code.slice(6);
  return CODE[code] || null;
}
function onRecKey(e) {
  e.preventDefault(); e.stopPropagation();
  if (['Control', 'Shift', 'Alt', 'Meta'].includes(e.key)) return;
  const k = codeName(e.code);
  if (!k) return;
  const combo = [e.ctrlKey && 'ctrl', e.shiftKey && 'shift', e.altKey && 'alt', e.metaKey && 'win', k].filter(Boolean).join('+');
  recording.input.value = combo;
  recording.input.dispatchEvent(new Event('input', { bubbles: true }));
  stopRecording();
}
// 마우스 옆 버튼(뒤로 3 · 앞으로 4)도 녹화. ctrl 등을 누른 채 눌러도 됨
function onRecMouse(e) {
  if (e.button !== 3 && e.button !== 4) return;
  e.preventDefault(); e.stopPropagation();
  if (e.type !== 'mousedown') return;
  const combo = [e.ctrlKey && 'ctrl', e.shiftKey && 'shift', e.altKey && 'alt', e.metaKey && 'win', e.button === 3 ? 'xbutton1' : 'xbutton2'].filter(Boolean).join('+');
  recording.input.value = combo;
  recording.input.dispatchEvent(new Event('input', { bubbles: true }));
  stopRecording();
}
const REC_MOUSE = ['mousedown', 'mouseup', 'auxclick'];
function startRecording(btn, input) {
  if (recording) return stopRecording();
  recording = { btn, input };
  btn.classList.add('rec'); btn.textContent = '키 입력 대기…';
  addEventListener('keydown', onRecKey, true);
  REC_MOUSE.forEach(t => addEventListener(t, onRecMouse, true));
}
// 편집 화면에서 마우스 옆 버튼이 브라우저 '뒤로 · 앞으로'로 페이지를 떠나지 않게
['mouseup', 'auxclick'].forEach(t => addEventListener(t, e => { if ((e.button === 3 || e.button === 4) && (S.edit || S.editorMode || S.setView)) e.preventDefault(); }, true));
function stopRecording() {
  if (!recording) return;
  removeEventListener('keydown', onRecKey, true);
  setTimeout(() => REC_MOUSE.forEach(t => removeEventListener(t, onRecMouse, true)), 300);   // 누른 버튼의 떼기까지 막고 나서 풂
  recording.btn.classList.remove('rec'); recording.btn.textContent = '녹화';
  const inp = recording.input;
  recording = null;
  inp?.dispatchEvent(new Event('change', { bubbles: true }));
}

/// 고밀도 화면에서 꽉 채우기와 확대에 쓸 정지 그림. GIF는 서버에서 따로 제한한다.
function shrinkImage(file, max = 1536, type = 'image/png') {
  return new Promise((resolve, reject) => {
    if (file.type === 'image/gif' && file.size > 60 * 1024 * 1024) return reject(new Error('움직이는 GIF: 60MB 이하만 가능'));
    if (file.type === 'image/svg+xml' || file.type === 'image/gif' || (file.type === 'image/webp' && file.size < 1024 * 1024)) {
      const fr = new FileReader(); fr.onload = () => resolve(fr.result); fr.onerror = reject; fr.readAsDataURL(file); return;
    }
    const img = new Image();
    img.onload = () => {
      const s = Math.min(1, max / Math.max(img.width, img.height));
      const c = document.createElement('canvas');
      c.width = Math.max(1, Math.round(img.width * s)); c.height = Math.max(1, Math.round(img.height * s));
      const ctx = c.getContext('2d');
      ctx.imageSmoothingQuality = 'high';
      ctx.drawImage(img, 0, 0, c.width, c.height);
      URL.revokeObjectURL(img.src);
      resolve(type === 'image/jpeg' ? c.toDataURL(type, 0.92) : c.toDataURL(type));
    };
    img.onerror = () => { URL.revokeObjectURL(img.src); reject(new Error('이미지 읽기 실패')); };
    img.src = URL.createObjectURL(file);
  });
}

// ---------------- 기기 · 프로필 ----------------
async function addVirtualDevice() {
  const T = await loadDefLayout();
  const id = 'vd' + newId(), pid = 'pf' + newId(), cur = prof();   // 새 버튼판은 지금 프로필(묶음)에만
  const n = S.cfg.devices.filter(d => d.kind === 'virtual').length + 1;
  save(cfg => {
    cfg.devices.push({ id, name: `가상 버튼판 ${n}`, kind: 'virtual', cols: 3, rows: 2, profile: pid, ...(T.virtual?.op ? { op: clone(T.virtual.op) } : {}),
      vsd: { mode: 'docked', hotkey: '', autoHide: false, hideEmpty: false, keySize: 76, opacity: 100, frame: '#2a2a2a' } });
    cfg.profiles.push({ id: pid, set: setOf(cur), name: cur?.name || '기본', device: id, apps: [], ...(T.virtual?.profile?.decor ? { decor: clone(T.virtual.profile.decor) } : {}), pages: [{ id: 'pg' + newId(), keys: {}, background: '' }], pinned: {} });
  }).then(ok => { if (ok) { S.devId = id; S.profId = pid; S.page = 0; S.folders = []; render(); openDeviceSettings(); } });
}

// ---------------- 밖에서 쓰기 (Tailscale Funnel 공개 주소, 폰에 VPN 없이) ----------------
function drawConn(r) {
  const el = $('#c-urls'); if (!el) return;
  const f = r.funnel;   // PC에서만 옴
  const fu = f ? (f.state === 'ready' ? f.url : '') : r.funnelUrl;
  // 주소는 공개 주소 하나만 (집 안·밖 다 됨)
  const go = t => `<button class="btn primary" id="c-fungo">${t}</button>`;
  const st = fu ? '' : !f ? '<span class="dim">없음</span>'
    : !f.available || !f.on ? '<span class="dim">꺼짐</span>'
    : ({ pin: `<span class="dim">PIN ${f.minPin}자리 이상</span>`, starting: '<span class="dim">연결 중…</span>', login: go('Tailscale 로그인'), enable: go('Funnel 허용') }[f.state] || '<span class="dim">연결 안 됨</span>');
  el.innerHTML = fu ? `<button class="url" data-copy="${esc(fu)}" title="복사">${esc(fu)}</button>` : st;
  $$('[data-copy]', el).forEach(bt => bt.onclick = () => { navigator.clipboard?.writeText(bt.dataset.copy); cfgFlash(bt); });
  const g = $('#c-fungo'); if (g) g.onclick = () => api('/api/funnel', { action: 'open' }).catch(err => toast(err.message, true));
}

// ---------------- 설정: PC·아이패드 = 왼쪽 메뉴 + 오른쪽 페이지 / 폰 = 목록 → 눌러서 들어감 ----------------
/// 버튼판 설정: 이 기기 모든 버튼의 불투명도 (버튼마다 정한 값에 곱함)
const OP_KINDS = [['icon', '아이콘'], ['text', '글자'], ['image', '그림'], ['key', '버튼'], ['bg', '배경']];
// [키, 아이콘, 이름, 폰 목록 아이콘 색]. '창'은 PC 버튼판(가상)만
const CFG_PAGES = [
  ['deck', 'grid', '버튼판 배치', '#398385', '행과 열, 배치 잠금'],
  ['profile', 'layers', '프로필', '#c27d38', '자동 전환, 복제, 내보내기'],
  ['look', 'contrast', '디자인', '#8164c8', '글자, 버튼 효과, 불투명도'],
  ['win', 'window', 'PC 창', '#5376c7', '항상 위, 표시 단축키'],
  ['conn', 'wifi', '기기 연결', '#388965', '휴대폰과 PC 연결'],
  ['app', 'download', '앱 관리', '#626d80', '업데이트, 변경 내역']
];
const CFG_OLD = { screen: 'look', font: 'look', image: 'look', phone: 'app', general: 'app', all: 'conn', make: 'profile' };
let cfgQ = Promise.resolve();
const cfgSave = fn => (cfgQ = cfgQ.then(() => save(fn)));
let cfgFind = '';
const cfgPagesFor = d => CFG_PAGES.filter(x => x[0] !== 'win' || d?.kind === 'virtual');
const cfgWide = host => !host.classList.contains('phone') && innerWidth >= 700;
const devIcon = d => d?.kind === 'virtual' ? 'grid' : d?.kind === 'phone' ? 'phone' : 'monitor';
/// 저장되면 그 줄이 살짝 빛남 (글 대신)
function cfgFlash(el) {
  const r = el?.closest('.cf') || el; if (!r) return;
  r.classList.remove('ok'); void r.offsetWidth; r.classList.add('ok');
  clearTimeout(r._okT); r._okT = setTimeout(() => r.classList.remove('ok'), 950);   // 화면을 다시 그려도 또 빛나지 않게
}

/// 설정 열기. 폰은 아래 '설정' 탭 화면으로, 넓은 화면은 가운데 창으로
function openCfgSheet(tab) {
  S.cfgTab = CFG_OLD[tab] ?? tab ?? '';
  if (useTabbar()) {
    $$('.overlay:not(.keep)').forEach(x => x.remove());
    const h = $('#app > .setpage .cfgbox');
    if (S.setView && h) { cfgUI(h, null, 'from-r'); $('#app > .setpage').scrollTop = 0; return; }
    S.setView = true; S.arrange = false;
    return render();
  }
  const ex = $('.overlay.cfgsheet .cfgbox');
  if (ex) return cfgUI(ex, ex._close, 'from-r');
  const o = sheet('<div class="cfgbox"></div>');
  o.classList.add('cfgsheet');
  const box = $('.cfgbox', o);
  box._close = () => o.remove();
  cfgUI(box, box._close);
}
function openDeviceSettings() { openCfgSheet('deck'); }
function openProfileSettings() { openCfgSheet('profile'); }
function openSettings() { openCfgSheet(''); }

/// 한 페이지의 내용 (찾기도 이걸로: 줄 이름을 모아서)
function cfgBody(tab) {
  const d = dev(), v = d.vsd || {}, virt = d.kind === 'virtual', p = prof(), s = S.cfg.settings;
  const row = (lab, inner, cls = '') => `<div class="cf ${cls}"><span class="cfl">${lab}</span><div class="cfc">${inner}</div></div>`;
  const sw = (id, on) => `<label class="tgl"><input type="checkbox" switch id="${id}" ${on ? 'checked' : ''}><i></i></label>`;
  const rng = (id, min, max, step, val, unit) => `<input type="range" id="${id}" min="${min}" max="${max}" step="${step}" value="${val}"><output>${val}${unit}</output>`;
  // 묶음: 위에 작은 제목(오른쪽에 그 묶음 전체에 하는 버튼), 아래 카드
  const sec = (t, inner, act = '') => inner ? `<section class="cfsec">${t || act ? `<h4><span>${t}</span>${act}</h4>` : ''}<div class="cfcard">${inner}</div></section>` : '';
  if (tab === 'deck') {
    return sec('',
        row('이름', `<input class="inp" id="c-name" value="${esc(d.name)}">`) +
        row('배치', `<span>열</span><input aria-label="열 수" class="inp num" type="number" id="c-cols" min="1" max="12" value="${d.cols}"><span>행</span><input aria-label="행 수" class="inp num" type="number" id="c-rows" min="1" max="12" value="${d.rows}">`) +
        row('배치 잠금', sw('c-lock', !!d.layoutLocked)) +
        (matchMedia('(pointer: coarse)').matches ? row('진동', sw('c-hap', hapticOn())) : '') +
        (virt ? row('빈 칸 숨기기', sw('c-hide', v.hideEmpty)) : '')) +
      (virt && S.cfg.devices.filter(x => x.kind === 'virtual').length > 1 ? `<div class="cfoot"><button class="btn danger" id="c-del">${svg('trash')}버튼판 삭제</button></div>` : '');
  }
  if (tab === 'profile') {
    // 이 버튼판의 프로필 목록 (누르면 그 프로필로) + 고른 프로필의 설정
    const list = profsOf(S.devId), others = S.cfg.profiles.filter(x => x.id !== p.id);
    return `<div class="plist">${list.map(x => `<button class="pitem ${x.id === p.id ? 'on' : ''}" data-pick="${esc(x.id)}">
        <span class="pn">${esc(x.name)}</span>${(x.apps || []).slice(0, 2).map(a => `<span class="papp">${esc(a)}</span>`).join('')}${x.id === d.profile ? '<span class="pdef">기본</span>' : ''}</button>`).join('')}
        <button class="pitem add" id="c-padd">${svg('plus')}<span class="pn">새 프로필</span></button></div>` +
      sec(esc(p.name),
        row('이름', `<input class="inp" id="c-pname" value="${esc(p.name)}">`) +
        row('자동 전환', `<input class="inp" id="c-papps" value="${esc((p.apps || []).join(', '))}" placeholder="프로그램 이름 (obs64)">${S.state.fg ? `<button class="btn chipbtn" id="c-pfg" title="지금 앞에 있는 프로그램">+ ${esc(S.state.fg)}</button>` : ''}`, 'wrap') +
        row('기본 프로필', sw('c-pdef', d.profile === p.id)) +
        row('모든 페이지 같은 배경', sw('c-bgone', bgOne(p))) +
        (others.length ? row('다른 프로필로 덮기', `<select class="inp" id="c-psrc">${others.map(x => `<option value="${esc(x.id)}">${esc(devById(x.device)?.name || '')} · ${esc(x.name)}</option>`).join('')}</select><button class="btn" id="c-pcopy">덮기</button>`) : '')) +
      `<div class="cfoot"><button class="btn" id="c-pdup">${svg('copy')}복제</button><button class="btn" id="c-pexp">${svg('upload')}내보내기</button><button class="btn" id="c-pimp">${svg('download')}가져오기</button>${list.length > 1 ? `<button class="btn danger" id="c-pdel">${svg('trash')}삭제</button>` : ''}</div>`;
  }
  if (tab === 'look') {
    // 효과: 이 프로필의 모든 버튼 (버튼 편집의 '효과 · 모든 버튼'과 같은 값)
    const dc = p.decor || {}, cur = dc.fx === 'shine' ? 'soft' : dc.fx || '';
    const fx = effectTiles(effectSample(selKey(), dc), 'data-cfx', cur);
    return sec('글자',
        row('글꼴', `<select class="inp" id="c-font"><option value="">기본</option>${s.font ? `<option value="${esc(s.font)}" selected>${esc(s.font)}</option>` : ''}</select>`) +
        row('크기', rng('c-fs', 60, 160, 1, +s.fontSize || 100, '%')) +
        row('굵게', sw('c-fb', s.fontBold)) +
        row('색', `${sw('c-fcauto', !s.fontColor)}<span class="dim small">자동</span>${colorBox('id="c-fc"', hex6(s.fontColor, '#f0f0f0'), { hidden: !s.fontColor })}`) +
        row('이름 보이기', sw('c-labels', s.showLabels !== false)),
        `<button class="btn" id="c-freset" title="버튼마다 따로 정한 글자 설정을 지우고 이 설정으로">모든 버튼에 적용</button>`) +
      sec('효과', row('모든 버튼', `<div class="fxs cfxs">${fx}</div>`, 'wrap')) +
      sec('버튼판',
        (virt ? row('테두리', colorBox('id="c-frame"', hex6(v.frame, '#2a2a2a'))) +
          row('누를 때 강조색', sw('c-acc', v.frameAccent !== false)) : '') +
        // 불투명도: 한 덩어리로 세 칸씩 (창은 가상 버튼판만)
        `<div class="opcap">불투명도</div><div class="opgrid">${[...(virt ? [['win', '창']] : []), ...OP_KINDS].map(([key, lab]) => {
          const val = key === 'win' ? v.opacity || 100 : d.op?.[key] ?? 100;
          return `<label class="opc"><span>${lab}<output>${val}%</output></span><input type="range" id="${key === 'win' ? 'c-op' : 'c-op-' + key}" min="${key === 'win' ? 20 : 0}" max="100" step="1" value="${val}"></label>`;
        }).join('')}</div>`);
  }
  if (tab === 'win') {
    return sec('',
      row('항상 위', sw('c-top', v.topmost !== false)) +
      row('띄우기', `<select class="inp" id="c-mode"><option value="docked" ${v.mode !== 'dynamic' ? 'selected' : ''}>그 자리에</option><option value="dynamic" ${v.mode === 'dynamic' ? 'selected' : ''}>마우스 위치에</option></select>`) +
      row('단축키', `<input class="inp" id="c-hot" value="${esc(v.hotkey || '')}" placeholder="없음"><button class="btn" id="c-rec">녹화</button>`) +
      row('누르면 숨기기', sw('c-auto', v.autoHide)));
  }
  if (tab === 'conn') {
    return sec('',
        `<div class="cf wrap"><span class="cfl">주소</span><div class="cfc" id="c-urls"><span class="dim">…</span></div></div>` +
        row('PIN', `<input class="inp pinin" id="c-pin" inputmode="numeric" maxlength="6" autocomplete="off" spellcheck="false" value="${S.local ? esc(s.pin || '') : ''}" data-now="${S.local ? esc(s.pin || '') : ''}" placeholder="새 PIN (숫자 6자리)"><button class="btn" id="c-pinbtn" disabled>바꾸기</button>`) +
        (!S.local ? row('알림', PUSH_OK ? `<button class="btn" id="c-push">${Notification.permission === 'granted' ? '알림 켜짐 · 시험' : '알림 켜기'}</button>` : '<span class="dim small">홈 화면 앱 · https 주소에서</span>') : '')) +
      sec('기기', `<div class="cfrows" id="c-devs"><div class="cf"><span class="dim small">…</span></div></div>`) +
      sec('', row('모든 기기 로그아웃', `<button class="btn" id="c-logout">로그아웃</button>`));
  }
  if (tab === 'app') {
    return sec('',
        `<div class="cf" id="c-updrow" hidden><span class="cfl">업데이트</span><div class="cfc"><button class="btn" id="c-upd">확인</button></div></div>` +
        row('패치노트', `<button class="btn" id="c-notes">보기</button>`) +
        (S.local ? row('PC 켜면 실행', sw('c-autostart', false)) : '') +
        row('관리자 창 입력', `<button class="btn" id="c-inh" disabled>…</button>`) +
        (!S.editorMode ? row('이 화면', `<select class="inp" id="c-dev">${S.cfg.devices.filter(x => x.kind !== 'virtual').map(x => `<option value="${esc(x.id)}" ${x.id === S.devId ? 'selected' : ''}>${esc(x.name)}</option>`).join('')}</select>`) : '')) +
      sec('', row('백업', `<button class="btn" id="c-bexp">내보내기</button><button class="btn" id="c-bimp">가져오기</button>`));
  }
  return '';
}

function cfgUI(host, close, anim) {
  const d = dev(), v = d.vsd || {}, virt = d.kind === 'virtual', p = prof(), s = S.cfg.settings;
  const pages = cfgPagesFor(d), wide = cfgWide(host);
  let tab = CFG_OLD[S.cfgTab] ?? S.cfgTab ?? '';
  if (tab && !pages.some(x => x[0] === tab)) tab = '';
  if (wide && !tab) tab = 'deck';
  S.cfgTab = tab;
  const scroller = () => wide ? $('.cfmain', host) : host.closest('.setpage') || host;
  // 같은 페이지를 다시 그릴 때는 스크롤 위치 그대로 (페이지를 바꿀 때만 맨 위로)
  const keepTop = host.dataset.tab === tab && host.dataset.wide === String(wide) ? scroller()?.scrollTop || 0 : 0;
  host.dataset.tab = tab; host.dataset.wide = wide;
  host.classList.toggle('wide', wide);
  host.classList.toggle('finding', !!cfgFind.trim() && (wide || !tab));
  const title = t => pages.find(x => x[0] === t)?.[2] || '';
  const me = `<div class="cfme"><span class="big">${svg(devIcon(d))}</span><span><b>${esc(d.name)}</b><small>프로필 '${esc(p.name)}' · ${d.cols}×${d.rows}</small></span></div>`;
  const find = `<label class="cffind">${svg('search')}<input placeholder="설정 찾기" value="${esc(cfgFind)}" spellcheck="false"></label>`;
  const x = close ? `<button class="tool cfx" aria-label="설정 닫기" data-x>${svg('close')}</button>` : '';
  if (wide) {
    host.innerHTML = `<div class="cfnav">${me}${find}<div class="cfmenu">${pages.map(([k, ic, t, color, desc]) => `<button class="mi ${k === tab ? 'on' : ''}" data-tab="${k}">${svg(ic)}<span>${t}<small>${desc}</small></span></button>`).join('')}</div></div>
      <div class="cfmain"><div class="cfhits"></div><h2 class="cfpt">${title(tab)}</h2><div class="cfbody ${anim || ''}">${cfgBody(tab)}</div></div>${x}`;
  } else if (!tab) {
    // 폰 첫 화면: 기기 카드 + 묶음 목록 (오른쪽에 지금 값)
    const val = { profile: profsOf(S.devId).length, conn: S.local ? 'PC' : S.online ? '연결 완료' : '끊김', app: '<span id="c-ver"></span>' };
    const item = ([k, ic, t, c, desc]) => `<button class="it" data-tab="${k}"><span class="ic" style="background:${c}">${svg(ic)}</span><span>${t}<small>${desc}</small></span><span class="v">${val[k] ?? ''}${svg('arrow-right')}</span></button>`;
    const group = ks => { const h = ks.map(k => pages.find(pp => pp[0] === k)).filter(Boolean).map(item).join(''); return h ? `<div class="cfcard list">${h}</div>` : ''; };
    host.innerHTML = `<h1 class="lt">설정</h1>${find}<div class="cfroot ${anim || ''}"><div class="cfhits"></div><div class="cfcard">${me}</div>${group(['deck', 'profile', 'look', 'win'])}${group(['conn', 'app'])}</div>${x}`;
    api('/api/update').then(u => { const e = $('#c-ver', host); if (e && u.version) e.textContent = 'v' + u.version; }).catch(() => { });
  } else {
    host.innerHTML = `<div class="cfnavbar"><button class="cfback" data-tab="">${svg('arrow-left')}<span>설정</span></button></div><h1 class="lt">${title(tab)}</h1><div class="cfbody ${anim || ''}">${cfgBody(tab)}</div>${x}`;
  }
  // 들어오는 애니메이션은 한 번만 (저장 뒤 화면을 다시 그릴 때 또 돌지 않게)
  const sc = scroller(); if (sc) sc.scrollTop = keepTop;
  setTimeout(() => $$('.cfbody, .cfroot', host).forEach(e => e.classList.remove('from-r', 'from-l')), 260);
  const q = sel => $(sel, host);
  const on = (sel, ev, fn) => q(sel)?.addEventListener(ev, fn);
  const order = k => pages.findIndex(pp => pp[0] === k);
  $$('[data-tab]', host).forEach(b => b.onclick = () => {
    const k = b.dataset.tab;
    if (k === tab && !host.classList.contains('finding')) return;
    cfgFind = '';
    S.cfgTab = k;
    cfgUI(host, close, !k || (wide && order(k) < order(tab)) ? 'from-l' : 'from-r');
    if (!wide) { const sc2 = scroller(); if (sc2) sc2.scrollTop = 0; }
  });
  on('[data-x]', 'click', () => close?.());
  // 설정 찾기: 모든 페이지의 줄 이름에서. 찾는 동안 그 자리에 결과 목록 (입력칸은 그대로 둬서 한글 조합이 안 끊김)
  const fin = q('.cffind input'), hits = q('.cfhits');
  if (fin && hits) {
    let idx = null;
    const showHits = () => {
      const qq = cfgFind.trim().toLowerCase();
      host.classList.toggle('finding', !!qq);
      if (!qq) return;
      idx ||= pages.flatMap(([k, , t]) => {
        const h = cfgBody(k), labs = new Set([t]);
        for (const m of h.matchAll(/class="cfl">([^<]+)</g)) labs.add(m[1]);
        for (const m of h.matchAll(/<h4><span>([^<]+)</g)) labs.add(m[1]);
        for (const m of h.matchAll(/class="opcap">([^<]+)</g)) labs.add(m[1]);
        return [...labs].map(l => [k, t, l]);
      });
      const list = idx.filter(([, t, l]) => (l + ' ' + t).toLowerCase().includes(qq)).slice(0, 30);
      hits.innerHTML = list.length ? list.map(([k, t, l]) => `<button class="cfhit" data-hit="${k}" data-lab="${l}"><span>${l}</span><small>${t}</small></button>`).join('') : '<div class="cfnone dim">없음</div>';
      $$('[data-hit]', hits).forEach(b => b.onclick = () => {
        const lab = b.dataset.lab;
        cfgFind = ''; S.cfgTab = b.dataset.hit;
        cfgUI(host, close, 'from-r');
        const r = [...$$('.cfl, .opcap, .cfsec h4 > span', host)].find(e => e.textContent === lab);
        const rr = r?.closest('.cf') || r?.closest('.cfsec');
        if (rr) { rr.scrollIntoView({ block: 'center' }); cfgFlash(rr); }
      });
    };
    fin.oninput = () => { cfgFind = fin.value; showHits(); };
    fin.onkeydown = e => { if (e.key === 'Escape' && fin.value) { e.stopPropagation(); fin.value = ''; cfgFind = ''; showHits(); } if (e.key === 'Enter') $('[data-hit]', hits)?.click(); };
    if (cfgFind.trim()) showHits();
  }
  if (!tab) return;
  // 슬라이더: 움직이는 동안 숫자만, 놓으면 저장
  $$('input[type=range]', host).forEach(r => r.addEventListener('input', () => {
    const o = r.nextElementSibling?.tagName === 'OUTPUT' ? r.nextElementSibling : r.closest('.opc')?.querySelector('output');
    if (o) o.textContent = r.value + (o.textContent.replace(/^[\d.]+/, ''));
  }));
  const dv = fn => cfgSave(cfg => { const x = devById(d.id, cfg); if (x) fn(x); });
  const vs = obj => dv(x => Object.assign(x.vsd ??= {}, obj));
  const st = obj => cfgSave(cfg => Object.assign(cfg.settings, obj));
  const done = el => r => { if (r) cfgFlash(el); };
  const num = (el, lo, hi, df) => Math.min(hi, Math.max(lo, +el.value || df));

  // 버튼판
  on('#c-name', 'change', e => dv(x => x.name = e.target.value.trim() || x.name).then(done(e.target)));
  on('#c-cols', 'change', e => dv(x => x.cols = num(e.target, 1, 12, 5)).then(done(e.target)));
  on('#c-rows', 'change', e => dv(x => x.rows = num(e.target, 1, 12, 3)).then(done(e.target)));
  on('#c-lock', 'change', e => dv(x => x.layoutLocked = e.target.checked).then(done(e.target)));
  on('#c-hap', 'change', e => { localStorage.setItem('deck.haptic', e.target.checked ? '1' : '0'); render(); });   // 이 기기만
  on('#c-hide', 'change', e => vs({ hideEmpty: e.target.checked }).then(done(e.target)));
  on('#c-del', 'click', async () => {
    if (!confirm(`'${d.name}' 버튼판을 삭제하시겠습니까?`)) return;
    if (await save(cfg => { cfg.devices = cfg.devices.filter(x => x.id !== d.id); cfg.profiles = cfg.profiles.filter(pp => pp.device !== d.id); })) {
      close?.(); S.devId = S.cfg.devices.find(x => x.kind === 'virtual').id; S.profId = dev().profile; render();
    }
  });
  // 창
  // '항상 위'는 버튼판 핀이나 트레이에서도 바뀌니까 지금 실제 상태로
  if (q('#c-top')) api('/api/info').then(r => { const t = q('#c-top'); if (t && typeof r.tops?.[d.id] === 'boolean') t.checked = r.tops[d.id]; }).catch(() => { });
  on('#c-top', 'change', e => vs({ topmost: e.target.checked }).then(done(e.target)));
  on('#c-mode', 'change', e => vs({ mode: e.target.value }).then(done(e.target)));
  on('#c-hot', 'change', e => vs({ hotkey: e.target.value.trim() }).then(done(e.target)));
  on('#c-rec', 'click', e => startRecording(e.currentTarget, q('#c-hot')));
  on('#c-auto', 'change', e => vs({ autoHide: e.target.checked }).then(done(e.target)));
  // 모양: 불투명도·테두리
  on('#c-op', 'change', e => vs({ opacity: +e.target.value }).then(done(e.target)));
  // 아이콘·글자·그림·버튼 불투명도: 끄는 동안 버튼에 바로 보이고, 놓으면 저장
  for (const [key] of OP_KINDS) {
    const el = q('#c-op-' + key);
    if (!el) continue;
    el.addEventListener('input', () => { const cur = dev(); cur.op = { ...(cur.op || {}), [key]: +el.value }; renderGrid(); });
    el.addEventListener('change', () => dv(x => x.op = { ...(x.op || {}), [key]: +el.value }).then(done(el)));
  }
  on('#c-frame', 'change', e => vs({ frame: e.target.value }).then(done(e.target)));
  on('#c-acc', 'change', e => vs({ frameAccent: e.target.checked }).then(done(e.target)));
  // 모양: 효과 (이 프로필 모든 버튼)
  $$('[data-cfx]', host).forEach(el => el.onclick = () => {
    const id = el.dataset.cfx;
    cfgSave(cfg => {
      const x = profById(p.id, cfg); if (!x) return;
      applyPreset(x, id);
      stampDecor(cfg);
    }).then(r => { if (r) { $$('[data-cfx]', host).forEach(y => { y.classList.toggle('on', y === el); $('button', y)?.setAttribute('aria-pressed', String(y === el)); }); cfgFlash(el); } });
  });
  // 프로필
  // 목록에서 고르면 그 프로필로 바뀌고, 버튼판도 그 배치로
  $$('[data-pick]', host).forEach(bt => bt.onclick = () => {
    const id = bt.dataset.pick;
    if (id === p.id) return;
    S.profId = id; S.page = 0; S.folders = []; S.sel = null; S.pinned = false; goProfile(id);
    render();
    const g = $('.grid'); if (g) { g.classList.remove('pswap'); void g.offsetWidth; g.classList.add('pswap'); }
    if (host.isConnected) cfgUI(host, close);
  });
  on('#c-padd', 'click', () => addProfile());
  const pv = fn => cfgSave(cfg => { const x = profById(p.id, cfg); if (x) fn(x, cfg); });
  const pset = fn => cfgSave(cfg => setBoards(profById(p.id, cfg), cfg).forEach(x => fn(x, cfg)));   // 묶음의 모든 버튼판에
  on('#c-pname', 'change', e => pset(x => x.name = e.target.value.trim() || x.name).then(done(e.target)));
  on('#c-bgone', 'change', e => pv(x => setBgMode(x, e.target.checked, S.page)).then(done(e.target)));
  on('#c-pdef', 'change', e => { if (!e.target.checked) { e.target.checked = true; return; } pset((x, cfg) => { const dd = devById(x.device, cfg); if (dd) dd.profile = x.id; }).then(done(e.target)); });
  const saveApps = el => pset(x => x.apps = el.value.split(',').map(t => t.trim()).filter(Boolean)).then(done(el));
  on('#c-papps', 'change', e => saveApps(e.target));
  on('#c-pfg', 'click', () => { const el = q('#c-papps'), cur = el.value.split(',').map(t => t.trim()).filter(Boolean); if (!cur.includes(S.state.fg)) { cur.push(S.state.fg); el.value = cur.join(', '); saveApps(el); } });
  on('#c-pdup', 'click', async () => {
    // 묶음째 복제 (PC·태블릿·폰 버튼판 모두)
    const sid = 'st' + newId(); let pid = '';
    if (await save(cfg => setBoards(profById(p.id, cfg), cfg).forEach(b => {
      const c = clone(b); c.id = 'pf' + newId(); c.set = sid; c.name = p.name + ' 복사본';
      c.pages.forEach(pg => { pg.id = 'pg' + newId(); reId(pg); }); reId({ keys: c.pinned || {} }); cfg.profiles.push(c);
      if (b.device === S.devId) pid = c.id;
    }))) { S.profId = pid; render(); goProfile(pid); if (host.isConnected) cfgUI(host, close); }
  });
  on('#c-pexp', 'click', () => exportProfile(p));
  on('#c-pimp', 'click', () => pickFile('.json,application/json', f => importProfileFile(f)));
  on('#c-pcopy', 'click', async () => {
    const src = profById(q('#c-psrc').value);
    if (!src || !confirm(`'${p.name}' 프로필을 '${src.name}' 내용으로 덮어쓰시겠습니까?`)) return;
    if (await save(cfg => { const x = profById(p.id, cfg); x.pages = fitPages(clone(src.pages), d); x.pinned = reId({ keys: clone(src.pinned || {}) }).keys; })) { S.page = 0; S.folders = []; render(); }
  });
  on('#c-pdel', 'click', async () => {
    if (!confirm(`'${p.name}' 프로필을 삭제하시겠습니까? (모든 기기 버튼판)`)) return;
    if (await save(cfg => {
      const gone = new Set(setBoards(profById(p.id, cfg), cfg).map(x => x.id));
      cfg.profiles = cfg.profiles.filter(x => !gone.has(x.id));
      for (const dd of cfg.devices) if (gone.has(dd.profile)) dd.profile = cfg.profiles.find(x => x.device === dd.id)?.id || '';
    })) {
      S.profId = dev().profile; S.page = 0; S.folders = []; render(); if (host.isConnected) cfgUI(host, close);
    }
  });
  // 모양: 글자
  on('#c-labels', 'change', e => st({ showLabels: e.target.checked }).then(done(e.target)));
  const fsel = q('#c-font');
  if (fsel) {
    api('/api/fonts').then(r => {
      const cur = s.font || '';
      fsel.innerHTML = '<option value="">기본</option>' + (r.fonts || []).map(f => `<option value="${esc(f.value)}" style="font-family:'${esc(f.value)}'" ${f.value === cur ? 'selected' : ''}>${esc(f.name)}</option>`).join('');
      if (cur && fsel.value !== cur) fsel.insertAdjacentHTML('beforeend', `<option value="${esc(cur)}" selected>${esc(cur)}</option>`);
    }).catch(() => { });
    const vals = () => ({ font: fsel.value, fontSize: +q('#c-fs').value, fontBold: q('#c-fb').checked, fontColor: q('#c-fcauto').checked ? '' : q('#c-fc').value });
    // 움직이는 동안에도 버튼 글자가 바로 바뀌어 보이게
    const preview = () => {
      const g = S.cfg.settings, keep = { font: g.font, fontSize: g.fontSize, fontBold: g.fontBold, fontColor: g.fontColor };
      Object.assign(g, vals());
      document.documentElement.style.setProperty('--kfont', g.font ? `"${g.font}", var(--uifont)` : 'var(--uifont)');
      renderGrid();
      Object.assign(g, keep);
    };
    const commit = e => st(vals()).then(done(e.target));
    on('#c-fs', 'input', preview);
    for (const id of ['#c-font', '#c-fs', '#c-fb', '#c-fc']) on(id, 'change', commit);
    on('#c-fcauto', 'change', e => { q('#c-fc').parentElement.hidden = e.target.checked; commit(e); });
  }
  on('#c-freset', 'click', async e => {
    const F = ['labelSize', 'bold', 'italic', 'underline', 'labelColor'];
    let n = 0;
    forEachKey(S.cfg, k => { if (F.some(f => f in k)) n++; });
    if (!n) return cfgFlash(e.target);
    if (!confirm(`버튼 ${n}개의 개별 글자 설정을 지우고 이 설정으로 맞추시겠습니까?`)) return;
    const strip = k => F.forEach(f => delete k[f]);
    if (await cfgSave(cfg => { forEachKey(cfg, strip); (cfg.drawer || []).forEach(strip); })) cfgFlash(e.target);
  });
  // 연결
  if (q('#c-urls') || q('#c-autostart') || q('#c-inh')) api('/api/info').then(r => {
    const au = q('#c-autostart'); if (au) au.checked = !!r.autostart;
    const ih = q('#c-inh'); if (ih) { ih.textContent = r.inputHelper === 2 ? '켜짐' : S.local ? '켜기' : 'PC에서 켜기'; ih.disabled = r.inputHelper === 2 || !S.local; }
    drawConn(r);
  }).catch(() => { });
  on('#c-pin', 'input', e => { const el = e.target; el.value = el.value.replace(/\D/g, '').slice(0, 6); q('#c-pinbtn').disabled = !el.value || el.value === el.dataset.now; });
  on('#c-pin', 'keydown', e => { if (e.key === 'Enter') q('#c-pinbtn').click(); });
  on('#c-pinbtn', 'click', async e => {
    const pin = q('#c-pin'), val = pin.value.trim();
    if (!/^\d{6}$/.test(val)) { const r = pin.closest('.cf'); r.classList.remove('bad'); void r.offsetWidth; r.classList.add('bad'); setTimeout(() => r.classList.remove('bad'), 400); toast('PIN: 숫자 6자리', true); return; }
    if (await save(() => { }, { newPin: val })) { if (S.local) { pin.dataset.now = val; } else pin.value = ''; e.target.disabled = true; cfgFlash(e.target); }
  });
  on('#c-push', 'click', async e => {
    const b = e.target; b.disabled = true;
    try { await pushSubscribe(true); await api('/api/push/test', {}); b.textContent = '알림 켜짐 · 시험'; cfgFlash(b); }
    catch (err) { toast(err.message, true); }
    finally { b.disabled = false; }
  });
  // 기기 목록: 마지막 접속 · 알림 · 하나씩 로그아웃
  const ago = s => { const m = (Date.now() / 1000 - s) / 60; return m < 1 ? '방금' : m < 60 ? `${Math.floor(m)}분 전` : m < 1440 ? `${Math.floor(m / 60)}시간 전` : `${Math.floor(m / 1440)}일 전`; };
  const drawDevs = () => { const box = q('#c-devs'); if (box) api('/api/devices').then(r => {
    const list = r.devices || [];
    box.innerHTML = list.length ? list.map(x => `<div class="cf"><span class="cfl">${esc(x.name)}${x.me ? ' <span class="dim small">· 이 기기</span>' : ''}</span><div class="cfc"><span class="dim small">${ago(x.seen)} · 알림 ${x.push ? '켜짐' : '꺼짐'}</span>${x.me ? '' : `<button class="btn" data-devout="${esc(x.id)}">로그아웃</button>`}</div></div>`).join('')
      : '<div class="cf"><span class="dim small">없음</span></div>';
    $$('[data-devout]', box).forEach(b => b.onclick = async () => { if (!confirm('이 기기를 로그아웃하시겠습니까?')) return; try { await api('/api/devices', { id: b.dataset.devout }); drawDevs(); } catch (err) { toast(err.message, true); } });
  }).catch(() => { }); };
  drawDevs();
  on('#c-logout', 'click', async e => { if (!confirm('모든 기기를 로그아웃하시겠습니까?')) return; try { await api('/api/logout-all', {}); cfgFlash(e.target); drawDevs(); } catch (err) { toast(err.message, true); } });
  // 앱
  on('#c-notes', 'click', showNotes);
  // 업데이트: 저장소가 정해져 있을 때만 줄이 보임. 새 버전이 있으면 '설치'로 바뀜
  const updBtn = q('#c-upd');
  if (updBtn) {
    const show = u => {
      q('#c-updrow').hidden = !u.repo;
      updBtn.classList.toggle('primary', !!u.latest);
      updBtn.textContent = u.latest ? `v${u.latest.version} 설치` : /받는 중|설치 중/.test(u.status) ? u.status : `v${u.version} · 확인`;
    };
    api('/api/update').then(show).catch(() => { });
    updBtn.onclick = async () => {
      try {
        let u = await api('/api/update');
        if (!u.latest) { updBtn.textContent = '확인 중…'; u = await api('/api/update', { action: 'check' }); show(u); if (!u.latest) toast(u.status || '최신 버전'); return; }
        if (!confirm(`v${u.latest.version}을 설치하시겠습니까?
프로그램이 잠깐 꺼졌다가 다시 켜집니다.`)) return;
        await api('/api/update', { action: 'install' });
        // 받는 동안 진행 표시 (프로그램이 꺼지면 연결이 끊겨 멈춤)
        const tick = async () => { try { const x = await api('/api/update'); show(x); if (/실패/.test(x.status)) return toast(x.status, true); setTimeout(tick, 700); } catch (_) { updBtn.textContent = '다시 켜는 중…'; waitBack(); } };
        // 다시 켜지면 화면 새로 열기 (폰·아이패드)
        const waitBack = () => setTimeout(async () => { try { const r = await fetch('/', { cache: 'no-store' }); if (r.ok) return location.reload(); } catch (_) { } waitBack(); }, 2000);
        tick();
      } catch (err) { toast(err.message, true); }
    };
  }
  // 관리자 창 입력: PC에 UAC 창이 뜸 (PC에서 '예')
  on('#c-inh', 'click', async e => {
    const b = e.target; b.disabled = true; b.textContent = 'PC에서 허용';
    try { const r = await api('/api/inputhelper', {}); if (!r.ok) { b.textContent = '취소됨'; b.disabled = false; return; } } catch (err) { toast(err.message, true); b.disabled = false; return; }
    for (let i = 0; i < 30; i++) { await new Promise(r => setTimeout(r, 1000)); try { const r = await api('/api/info'); if (r.inputHelper === 2) { b.textContent = '켜짐'; return; } } catch (_) { } }
    b.textContent = '켜기'; b.disabled = false;
  });
  on('#c-autostart', 'change', async e => { try { await api('/api/autostart', { enabled: e.target.checked }); cfgFlash(e.target); } catch (err) { toast(err.message, true); } });
  on('#c-dev', 'change', e => { S.devId = e.target.value; S.profId = S.state.active?.[S.devId] || dev().profile; S.page = 0; S.folders = []; localStorage.setItem('deck.dev', S.devId); render(); if (host.isConnected) cfgUI(host, close); cfgFlash(q('#c-dev')); });
  on('#c-bexp', 'click', async () => {
    const c = clone(S.cfg); delete c.settings.pin;
    const keys = c.profiles.flatMap(pp => pp.pages.flatMap(pg => allKeysIn(pg)).concat(allKeysIn({ keys: pp.pinned || {} })));
    c.images = await collectImages(keys, c.profiles.flatMap(pp => pp.pages.map(pg => pg.background)));
    download(`mydeck-backup-${new Date().toISOString().slice(0, 10)}.json`, c);
  });
  on('#c-bimp', 'click', () => pickFile('.json,application/json', async f => {
    try {
      const c = JSON.parse(await f.text());
      if (!Array.isArray(c.profiles) && !Array.isArray(c.pages)) throw new Error('전체 백업 파일 아님');
      if (!confirm('현재 설정을 이 파일로 바꾸시겠습니까?')) return;
      if (c.profiles) await restoreImages(c.profiles.flatMap(pp => pp.pages.flatMap(pg => allKeysIn(pg)).concat(allKeysIn({ keys: pp.pinned || {} }))), c.images, c.profiles.flatMap(pp => pp.pages));
      if (await save(cfg => {
        if (c.profiles) { cfg.devices = c.devices; cfg.profiles = c.profiles; } else { cfg.pages = c.pages; delete cfg.devices; delete cfg.profiles; }
        for (const k of ['showLabels', 'font', 'fontSize', 'fontBold', 'fontColor', 'imageOpacity', 'imageFit']) if (c.settings && k in c.settings) cfg.settings[k] = c.settings[k];
      })) { close?.(); await load(); }
    } catch (err) { toast(err.message || '파일 읽기 실패', true); }
  }));
}

// ---------------- 폰: 아래 탭 (버튼 · 편집 · 설정) ----------------
const TABBAR = [['view', 'grid', '버튼판'], ['edit', 'pencil', '편집'], ['set', 'sliders', '설정']];
const useTabbar = () => narrow() && !S.editorMode;
function tabbarHTML() {
  const cur = S.setView ? 'set' : S.edit ? 'edit' : 'view';
  return `<nav class="tabbar" aria-label="주 메뉴">${TABBAR.map(([k, ic, t]) => `<button class="${k === cur ? 'on' : ''}" data-tb="${k}" aria-current="${k === cur ? 'page' : 'false'}"><i class="tab-highlight"></i>${svg(ic)}<span>${t}</span></button>`).join('')}</nav>`;
}
function bindTabbar() {
  $$('[data-tb]').forEach(b => b.onclick = () => {
    const k = b.dataset.tb, wasSet = !!S.setView;
    const previous = $('.tabbar .on')?.getBoundingClientRect().left ?? 0;
    const shift = previous - b.getBoundingClientRect().left;
    if (shift && !matchMedia('(prefers-reduced-motion: reduce)').matches) requestAnimationFrame(() => {
      $('.tabbar .on .tab-highlight')?.animate([{transform:`translateX(${shift}px)`},{transform:'none'}],{duration:230,easing:'cubic-bezier(.2,.8,.25,1)'});
    });
    if (k === 'set') {
      // 설정 안쪽 페이지에서 한 번 더 누르면 첫 화면으로
      if (wasSet) { const h = $('#app > .setpage .cfgbox'); if (h && S.cfgTab) { S.cfgTab = ''; cfgUI(h, null, 'from-l'); $('#app > .setpage').scrollTop = 0; } return; }
      openSettings(); studioMotion($('.setpage'), 12); return;
    }
    S.setView = false; S.arrange = false;
    if (k === 'edit') { if (S.edit && !wasSet) return; if (!S.edit) { S.edit = true; S.profId = prof().id; S.sel = null; } }
    else { if (!S.edit && !wasSet) return; S.edit = false; S.sel = null; S.pinned = false; setTimeout(checkCode, 600); }
    $$('.overlay:not(.keep)').forEach(x => x.remove());
    tabAnim();
  });
}
/// 탭을 바꿀 때만 화면이 살짝 올라오며 바뀜 (저장 뒤 다시 그릴 때는 안 움직임)
function tabAnim() { render(); const a = $('#app'); a.classList.remove('tabin'); void a.offsetWidth; a.classList.add('tabin'); clearTimeout(a._tt); a._tt = setTimeout(() => a.classList.remove('tabin'), 300); }
/// 폰 설정 화면 (저장 뒤 render()가 불려도 입력 중인 칸이 그대로 있게 한 번만 만듦)
function renderSetPage() {
  const was = $('#app > .setpage');
  if (was) { $('#app > .tabbar')?.remove(); return; }
  $('#app').innerHTML = `<div class="offline" hidden>PC 연결 끊김 · 다시 연결 중…</div><div class="setpage"><div class="cfgbox phone"></div></div>`;
  cfgUI($('#app .setpage .cfgbox'), null);
}

// 기본 배치 (default-layout.json: 기기 종류별 배치·효과, 그림 파일·개인 정보 없음)
let defLayout = null;
const loadDefLayout = async () => defLayout ??= await fetch('/default-layout.json').then(r => r.ok ? r.json() : {}).catch(() => ({}));
async function addProfile() {
  // 새 프로필 = PC·태블릿·폰 버튼판 묶음 (지금 기기가 가상 버튼판이면 그것도). 배치·효과는 기본 배치에서
  const T = await loadDefLayout();
  const sid = 'st' + newId(); let pid = '';
  save(cfg => {
    const devs = baseDevs(cfg); if (!devs.some(d => d.id === S.devId)) devs.push(devById(S.devId, cfg));
    for (const d of devs) {
      const t = devs.indexOf(d) < 3 ? T[d.kind]?.profile : null;
      const b = { id: 'pf' + newId(), set: sid, name: '새 프로필', device: d.id, apps: [], pages: t ? fitPages(clone(t.pages), d) : [{ id: 'pg' + newId(), keys: {}, background: '' }], pinned: {} };
      if (t?.decor) b.decor = clone(t.decor);
      cfg.profiles.push(b); if (d.id === S.devId) pid = b.id;
    }
  }).then(ok => { if (ok) { S.profId = pid; S.page = 0; S.folders = []; render(); goProfile(pid); openProfileSettings(); } });
}

/// 다른 기기 배열로 옮길 때: 칸 번호가 넘치면 빈 칸·다음 페이지로
function fitPages(pages, d) {
  const n = d.cols * d.rows, out = [];
  const flat = [];
  pages.forEach((pg, i) => keyEntries(pg).forEach(([pos, k]) => { if (k.action?.type !== 'nav') flat.push([i, pos, reId(k)]); }));
  const newPage = () => ({ id: 'pg' + newId(), keys: {}, background: '' });
  for (const [pi, pos, k] of flat) {
    while (out.length <= pi) out.push(newPage());
    let p = pi, slot = pos;
    while (slot >= n || out[p].keys[slot]) { if (slot >= n) { slot = 0; p++; } else slot++; while (out.length <= p) out.push(newPage()); }
    out[p].keys[slot] = k;
  }
  if (!out.length) out.push(newPage());
  return out.slice(0, 10);
}

// ---------------- 내보내기 / 가져오기 ----------------
async function toDataURL(url) {
  const b = await (await fetch(url)).blob();
  return await new Promise((res, rej) => { const fr = new FileReader(); fr.onload = () => res(fr.result); fr.onerror = rej; fr.readAsDataURL(b); });
}
function allKeysIn(x, out = []) { for (const k of Object.values(x?.keys || {})) { out.push(k); allKeysIn(k, out); } return out; }
async function collectImages(keys, extra = []) {
  const imgs = {};
  for (const u of [...keys.flatMap(k => [k.image, k.state?.image]), ...extra]) if (u && !imgs[u]) { try { imgs[u] = await toDataURL(u); } catch (_) { } }
  return imgs;
}
async function restoreImages(keys, imgs, pages = []) {
  const map = {};
  for (const [u, d] of Object.entries(imgs || {})) { try { map[u] = (await api('/api/icon', { data: d })).url; } catch (_) { } }
  for (const k of keys) { if (k.image) k.image = map[k.image] || ''; if (k.state?.image) k.state.image = map[k.state.image] || ''; }
  for (const pg of pages) if (pg.background) pg.background = map[pg.background] || '';
}
function download(name, obj) {
  const a = document.createElement('a');
  a.href = URL.createObjectURL(new Blob([JSON.stringify(obj, null, 2)], { type: 'application/json' }));
  a.download = name.replace(/[\\/:*?"<>|]/g, '_');
  a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 2000);
}
async function exportKey(k) {
  download(`키-${k.label || 'key'}.mydeck.json`, { format: 'mydeck-key', version: 2, key: k, images: await collectImages([k, ...allKeysIn(k)]) });
}
async function exportProfile(p) {
  const keys = p.pages.flatMap(pg => allKeysIn(pg)).concat(allKeysIn({ keys: p.pinned || {} }));
  download(`프로필-${p.name}.mydeck.json`, { format: 'mydeck-profile', version: 2, profile: p, images: await collectImages(keys, p.pages.map(pg => pg.background)) });
}
async function importKeyFile(f, pos) {
  try {
    const j = JSON.parse(await f.text());
    const k = j.key || j.button;
    if (!k) throw new Error('키 파일 아님 (.mydeck.json)');
    await restoreImages([k, ...allKeysIn(k)], j.images);
    reId(k);
    delete k.pos; delete k.posTab; delete k.posPhone;
    edit(cfg => contOf(cfg).keys[pos] = k);
    S.sel = pos; drawInspector();
    toast('가져오기 완료');
  } catch (e) { toast(e.message || '파일 읽기 실패', true); }
}
async function importProfileFile(f) {
  try {
    const j = JSON.parse(await f.text());
    const p = j.profile;
    if (!p?.pages) throw new Error('프로필 파일 아님 (.mydeck.json)');
    const keys = p.pages.flatMap(pg => allKeysIn(pg)).concat(allKeysIn({ keys: p.pinned || {} }));
    await restoreImages(keys, j.images, p.pages);
    p.id = 'pf' + newId(); p.set = 'st' + newId(); p.device = S.devId; p.pages = fitPages(p.pages, dev()); p.pinned = reId({ keys: p.pinned || {} }).keys;
    if (await save(cfg => cfg.profiles.push(p))) { S.profId = p.id; S.page = 0; S.folders = []; render(); toast(`'${p.name}' 프로필 가져오기 완료`); }
  } catch (e) { toast(e.message || '파일 읽기 실패', true); }
}

// ---------------- 조명 색 고르기 ----------------
function hsvHex(h, s, v) {
  const f = n => { const k = (n + h / 60) % 6; return v - v * s * Math.max(0, Math.min(k, 4 - k, 1)); };
  return '#' + [f(5), f(3), f(1)].map(x => Math.round(x * 255).toString(16).padStart(2, '0')).join('');
}
function hexHsv(hex) {
  const n = parseInt(hex.slice(1), 16), r = (n >> 16) / 255, g = ((n >> 8) & 255) / 255, b = (n & 255) / 255;
  const max = Math.max(r, g, b), d = max - Math.min(r, g, b);
  let h = 0;
  if (d) h = max === r ? 60 * (((g - b) / d) % 6) : max === g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
  return { h: (h + 360) % 360, s: max ? d / max : 0, v: Math.max(0.02, max) };
}
async function openColorPicker() {
  let info = { recent: [], last: '' };
  try { info = await api('/api/rgb'); } catch (e) { if (e.status === 401) return; }
  if (info.available === false) return toast('OpenRGB 없음', true);
  const c = hexHsv(/^#[0-9a-f]{6}$/i.test(info.last || '') ? info.last : '#ffffff');
  const sw = list => list.map(([n, hex]) => `<button class="sw" style="background:${hex}" data-cp="${hex}" title="${esc(n)}"></button>`).join('');
  const o = sheet(`<div class="pane">
    <h2>조명 색<span class="sp"></span><button class="tool" data-x>${svg('close')}</button></h2>
    <div class="cp-prev" id="cp-prev"><span id="cp-hex"></span></div>
    <div class="row"><span class="lab">색상</span><input type="range" class="cp-bar cp-hue" id="cp-h" min="0" max="359"></div>
    <div class="row"><span class="lab">밝기</span><input type="range" class="cp-bar" id="cp-v" min="2" max="100"></div>
    <div class="row"><span class="lab">자주 쓰는 색</span><div class="swatches">${sw(RGB_COMMON)}</div></div>
    <div class="row"><span class="lab">최근</span><div class="swatches">${(info.recent || []).length ? sw(info.recent.map(x => [x, x])) : '<span class="dim" style="font-size:12px">없음</span>'}</div></div>
    <div class="foot"><span class="dim" id="cp-st" style="font-size:12px"></span><span class="sp"></span><button class="btn primary" data-apply>적용</button></div></div>`);
  const hue = $('#cp-h', o), val = $('#cp-v', o);
  const cur = () => hsvHex(c.h, c.s, c.v);
  const paint = () => {
    const hex = cur();
    hue.value = Math.round(c.h); val.value = Math.round(c.v * 100);
    $('#cp-prev', o).style.cssText = `background:${hex};color:${lightBg(hex) ? '#151515' : '#f0f0f0'}`;
    $('#cp-hex', o).textContent = hex;
    val.style.background = `linear-gradient(to right, #000, ${hsvHex(c.h, c.s, 1)})`;
  };
  paint();
  hue.oninput = () => { c.h = +hue.value; c.s = 1; paint(); };
  val.oninput = () => { c.v = Math.max(0.02, +val.value / 100); paint(); };
  o.addEventListener('click', async e => {
    const t = e.target.closest('button');
    if (!t) return;
    if (t.hasAttribute('data-x')) return o.remove();
    if (t.dataset.cp) { Object.assign(c, hexHsv(t.dataset.cp)); return paint(); }
    if (t.hasAttribute('data-apply')) {
      const st = $('#cp-st', o);
      t.disabled = true; st.textContent = '적용 중…';
      try { const r = await api('/api/rgb', { color: cur() }); st.textContent = r.ok ? '적용됨' : r.message; if (!r.ok) toast(r.message, true); }
      catch (err) { st.textContent = err.message; } finally { t.disabled = false; }
    }
  });
}

// ---------------- 전체 설정 ----------------
// ---------------- PIN ----------------
function showLogin() {
  if (S.es) { S.es.close(); S.es = null; }
  $('.overlay')?.remove();
  let pin = '';
  $('#app').innerHTML = `<div class="login">
    <h1>My Deck</h1><p>PIN 입력 (PC의 설정 → 연결)</p>
    <div class="pin-dots"></div>
    <div class="pad">${[1, 2, 3, 4, 5, 6, 7, 8, 9].map(n => `<button data-n="${n}">${n}</button>`).join('')}
      <button data-n="back" aria-label="지우기">${svg('arrow-left')}</button><button data-n="0">0</button><button data-n="ok" style="font-size:15px;font-weight:600">확인</button></div>
    <div class="msg"></div></div>`;
  $$('.pad svg').forEach(s => { s.style.width = '20px'; s.style.margin = 'auto'; });
  const dots = () => $('.pin-dots').innerHTML = Array.from({ length: 6 }, (_, i) => `<i class="${i < pin.length ? 'f' : ''}"></i>`).join('');
  dots();
  const submit = async () => {
    if (pin.length !== 6) return;
    try { await api('/api/login', { pin }); document.onkeydown = null; load(); }
    catch (e) { $('.login .msg').textContent = e.message; pin = ''; dots(); }
  };
  const tap = n => {
    $('.login .msg').textContent = '';
    if (n === 'back') pin = pin.slice(0, -1);
    else if (n === 'ok') return submit();
    else if (pin.length < 6) pin += n;
    dots();
    if (pin.length === 6) submit();
  };
  // 빠르게 눌러도 놓치지 않게 pointerdown에서 바로 받음
  $$('.pad button').forEach(b => b.addEventListener('pointerdown', e => { e.preventDefault(); tap(b.dataset.n); }));
  document.onkeydown = e => { if (/^\d$/.test(e.key)) tap(e.key); else if (e.key === 'Backspace') tap('back'); else if (e.key === 'Enter') tap('ok'); };
}

addEventListener('keydown', e => {
  if (e.key === 'Escape' && !recording) {
    const menu = $('.ctx'), overlay = $$('.overlay').at(-1);
    if (menu) { menu.remove(); return; }
    if (overlay) {
      if (overlay.classList.contains('makersheet')) closeMaker();
      else if (overlay.matches('.cfgsheet')) overlay.remove();
      return;
    }
    if (S.preview) { $('[data-act=preview]')?.click(); return; }
    if (S.edit && !S.setView && !e.target.closest('input,textarea,select')) $('[data-return]')?.click();
    return;
  }
  if (!S.edit || S.setView || S.preview || $('.overlay') || recording || ['INPUT', 'TEXTAREA', 'SELECT'].includes(document.activeElement?.tagName)) return;
  const k = selKey();
  if (S.sel === null) return;
  if ((e.ctrlKey || e.metaKey) && e.key === 'c' && k) { S.clip = clone(k); toast('복사됨'); }
  if ((e.ctrlKey || e.metaKey) && e.key === 'x' && k) { S.clip = clone(k); const pos = S.sel; edit(cfg => delete contOf(cfg).keys[pos]); }
  if ((e.ctrlKey || e.metaKey) && e.key === 'v' && S.clip) { const c2 = reId(clone(S.clip)), pos = S.sel; edit(cfg => contOf(cfg).keys[pos] = c2); }
  if (e.key === 'Delete' && k) delKeyAt(S.sel);
});

// ---------------- Ctrl+Z 되돌리기 / Ctrl+Y 다시하기 (PC 버튼판 창에서 바꾼 것도 포함, 서버에 50단계 기록) ----------------
let undoBusy = false;
async function undoStep(redo) {
  if (undoBusy) return;
  undoBusy = true;
  try {
    // 아직 안 보낸 수정이 있으면 먼저 저장해야 그 수정부터 되돌아감
    if (S.dirty || S.pushing) { clearTimeout(pushTimer); while (S.pushing) await new Promise(r => setTimeout(r, 50)); if (S.dirty) await push(); }
    const r = await api('/api/undo', { redo });
    const g = $('.grid');
    if (!r.ok) { g?.classList.remove('nope'); void g?.offsetWidth; g?.classList.add('nope'); setTimeout(() => g?.classList.remove('nope'), 400); return; }
    await load();
    const cb = $('.overlay.cfgsheet .cfgbox'); if (cb) cfgUI(cb, cb._close);   // 열린 설정 창 값도 되돌린 값으로
    const g2 = $('.grid');
    if (g2) { g2.classList.add(redo ? 'redo' : 'undo'); setTimeout(() => g2.classList.remove('undo', 'redo'), 450); }
  } catch (e) { if (e.status !== 401) toast(e.message, true); }
  finally { undoBusy = false; }
}
addEventListener('keydown', e => {
  if (!(e.ctrlKey || e.metaKey) || e.altKey || recording) return;
  const k = e.key.toLowerCase();
  if (k !== 'z' && k !== 'y') return;
  // 글자 칸 안에서는 그 칸의 되돌리기
  if (['INPUT', 'TEXTAREA'].includes(document.activeElement?.tagName) && document.activeElement.type !== 'range' && document.activeElement.type !== 'checkbox') return;
  e.preventDefault();
  undoStep(k === 'y' || (k === 'z' && e.shiftKey));
});

// 느린 외부 연결에서 아이콘 목록 때문에 버튼판 전체가 멈추지 않도록 한다.
const bootIcons = fetch('/icons.json').then(r => r.json()).then(j => {
  ICONS = j;
  if (S.cfg && !S.edit && !S.setView && !dragging && !S.swiping) renderGrid({ soft: true });
}).catch(() => {});
Promise.race([bootIcons, new Promise(resolve => setTimeout(resolve, 2000))]).then(load);
