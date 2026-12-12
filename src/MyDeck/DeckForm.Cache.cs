using System;
using System.Collections.Generic;
using System.Linq;
using WMI = System.Windows.Media.Imaging;

namespace MyDeck
{
    /// 장(페이지)마다 만든 키를 버리지 않고 모아 둠 → 다시 오거나 넘길 때 새로 만들 필요 없음 (첫 장면이 안 끊김).
    /// 설정이 바뀌면(버전) 모두 버림. 옆 장은 한가할 때 미리 만들어 둠
    sealed partial class DeckForm
    {
        readonly Dictionary<string, List<Slot>> _slotCache = new();
        readonly List<string> _slotOrder = new();
        string _slotKey;
        int _slotVer = -1;
        const int SlotCacheMax = 6;

        /// 이 장의 키 묶음 이름 (자동으로 채우는 폴더는 모아 두지 않음)
        string SlotKey(int page, int sub) => _autoSig != null || _cfg == null ? null
            : $"{_profileId}|{page}|{sub}|{string.Join(",", _folders)}|{Cols}x{Rows}|{Vsd.Bool("hideEmpty")}|{_cfg.Int("version")}";

        void CheckSlotVer()
        {
            int v = _cfg?.Int("version") ?? -1;
            if (v == _slotVer) return;
            _slotVer = v;
            foreach (var l in _slotCache.Values) foreach (var s in l) s.Dispose();
            _slotCache.Clear(); _slotOrder.Clear();
        }

        void StashSlots(string key, List<Slot> slots)
        {
            if (slots.Count == 0) return;
            if (key == null || !key.EndsWith("|" + _slotVer)) { foreach (var s in slots) s.Dispose(); return; }
            foreach (var s in slots) if (s is KeyItem k) { k.CancelPress(); k.Preview = false; k.CarryHide = 1; k.Opacity = 1; k.Busy = false; }
            if (_slotCache.Remove(key, out var old)) { foreach (var s in old) if (!slots.Contains(s)) s.Dispose(); _slotOrder.Remove(key); }
            _slotCache[key] = slots.ToList();
            _slotOrder.Add(key);
            while (_slotOrder.Count > SlotCacheMax)
            {
                var k0 = _slotOrder[0]; _slotOrder.RemoveAt(0);
                if (_slotCache.Remove(k0, out var gone)) foreach (var s in gone) s.Dispose();
            }
        }

        List<Slot> TakeSlots(string key)
        {
            if (key == null || !_slotCache.Remove(key, out var l)) return null;
            _slotOrder.Remove(key);
            foreach (var s in l) if (s is KeyItem k) { k.CarryHide = 1; k.Opacity = 1; k.Busy = false; k.RefreshState(); }
            return l;
        }

        /// i번째 장의 키를 만듦 (모아 둔 게 있으면 그걸). 지금 장 정보를 잠깐 바꿨다 되돌림
        (List<Slot> slots, string key, WMI.BitmapSource bg, System.Numerics.Vector3 fit) SlotsOfPage(int page, int sub, bool subMode)
        {
            int savePage = _pageIdx, saveSub = _sub, saveSubPages = _subPages;
            var saveItems = _items; var saveSig = _autoSig;
            try
            {
                if (subMode) _sub = sub;
                else { _pageIdx = page; _items = new(); BuildItems(); }
                var key = SlotKey(_pageIdx, _sub);
                var bg = BgFixed ? null : BgSource(BgNow());
                var fit = FitNow();
                var got = TakeSlots(key);
                if (got != null) return (got, key, bg, fit);
                int n = _items.Count == 0 ? 0 : _items.Max(t => t.pos) + 1;
                int k = _sub;
                var cells = DeckWindow.PageCells(n, Cols * Rows, InFolder, ref k, out var pages);
                _sub = k; _subPages = pages;
                return (MakeSlots(cells), key, bg, fit);
            }
            finally
            {
                _pageIdx = savePage; _sub = saveSub; _subPages = saveSubPages; _items = saveItems; _autoSig = saveSig;
            }
        }

        /// 이전·다음 장의 키를 한가할 때 미리 만들고 한 번 준비(글자·그림자·굴절)해 둠
        void PrewarmPages()
        {
            if (_cfg == null || IsDisposed || InFolder || _swiping || _swSettling || _ctx == null) return;
            int pc = PageCount;
            if (pc < 2) return;
            CheckSlotVer();
            double now = Now;
            foreach (var i in new[] { _pageIdx - 1, _pageIdx + 1 })
            {
                if (i < 0 || i >= pc) continue;
                var (slots, key, bg, fit) = SlotsOfPage(i, 0, false);
                if (key == null) { foreach (var s in slots) s.Dispose(); continue; }
                var bref = new BgRef { Src = bg ?? _bgSrc, Rect = _area, Opacity = (float)Op("bg"), Fit = bg == null ? _bgFit : fit };
                for (int j = 0; j < slots.Count; j++)
                {
                    slots[j].Index = j; slots[j].Size = _size;
                    if (slots[j] is KeyItem ki) try { ki.Prepare(_ctx, CellPos(j), bref, now); } catch (Exception e) { Log.Write("미리 준비 실패: " + e.Message); }
                }
                StashSlots(key, slots);
            }
        }
    }
}
