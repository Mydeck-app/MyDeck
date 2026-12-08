using System;
using System.Linq;
using System.Text.Json.Nodes;
using Windows.Devices.Radios;

namespace MyDeck
{
    /// 와이파이·블루투스 켜기/끄기 (윈도우 빠른 설정과 같음)
    static class Radios
    {
        public static string Run(JsonNode a)
        {
            var what = a.Str("what", "bluetooth");
            var kind = what == "wifi" ? RadioKind.WiFi : RadioKind.Bluetooth;
            var name = what == "wifi" ? "와이파이" : "블루투스";
            Radio.RequestAccessAsync().AsTask().GetAwaiter().GetResult();
            var r = Radio.GetRadiosAsync().AsTask().GetAwaiter().GetResult().FirstOrDefault(x => x.Kind == kind)
                ?? throw new Exception(name + " 장치 없음");
            var mode = a.Str("mode", "toggle");
            bool on = mode == "on" || (mode == "toggle" && r.State != RadioState.On);
            var res = r.SetStateAsync(on ? RadioState.On : RadioState.Off).AsTask().GetAwaiter().GetResult();
            if (res != RadioAccessStatus.Allowed) throw new Exception(name + " 바꾸기 거부됨 (윈도우 설정 > 개인정보 > 라디오 허용 확인)");
            return $"{name} {(on ? "켜짐" : "꺼짐")}";
        }

        /// 상태 표시용: 켜져 있는지 (모르면 null)
        public static bool? IsOn(string what)
        {
            try
            {
                var kind = what == "wifi" ? RadioKind.WiFi : RadioKind.Bluetooth;
                var r = Radio.GetRadiosAsync().AsTask().GetAwaiter().GetResult().FirstOrDefault(x => x.Kind == kind);
                return r == null ? null : r.State == RadioState.On;
            }
            catch { return null; }
        }
    }
}
