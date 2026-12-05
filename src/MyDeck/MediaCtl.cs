using System;
using System.Threading.Tasks;
using Windows.Media.Control;

namespace MyDeck
{
    /// 재생/일시정지·다음·이전·정지를 키보드 키 대신 Windows 미디어 제어로 보냄.
    /// 키보드 미디어 키는 앞에 있는 창(예: 크롬)에도 키 입력으로 들어가서, 크롬이 한 번 멈추고
    /// 페이지 안 플레이어가 그 키를 받아 또 한 번 바꾸는(멈췄다 바로 재생) 일이 생김.
    static class MediaCtl
    {
        /// 보냈으면 true, 미디어 세션이 없거나 실패하면 false (그때는 키보드 키로)
        public static bool Try(string key)
        {
            try
            {
                var t = Task.Run(async () =>
                {
                    var mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                    var s = mgr?.GetCurrentSession();
                    if (s == null) { Log.Write($"미디어 제어: 재생 중인 앱 없음 → 키보드 키로 ({key})"); return false; }
                    Log.Write($"미디어 제어: {key} → {s.SourceAppUserModelId}");
                    return key switch
                    {
                        "playpause" => await s.TryTogglePlayPauseAsync(),
                        "nexttrack" => await s.TrySkipNextAsync(),
                        "prevtrack" => await s.TrySkipPreviousAsync(),
                        "mediastop" => await s.TryStopAsync(),
                        _ => false,
                    };
                });
                return t.Wait(1500) && t.Result;
            }
            catch { return false; }
        }
    }
}
