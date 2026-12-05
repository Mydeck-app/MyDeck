using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;

namespace MyDeck
{
    /// 사운드보드: 소리 파일 재생 / 모두 멈추기 (기본 출력 장치로)
    static class Sound
    {
        static readonly List<MediaPlayer> Playing = new();

        public static string Play(JsonNode a)
        {
            var file = Environment.ExpandEnvironmentVariables(a.Str("file").Trim().Trim('"'));
            if (file == "" || !File.Exists(file)) throw new Exception("소리 파일 없음");
            double vol = Math.Clamp(a.Int("volume", 100), 0, 100) / 100.0;
            bool stopOthers = a.Bool("stopOthers");
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                if (stopOthers) StopAllCore();
                var p = new MediaPlayer { Volume = vol };
                p.MediaEnded += (s, e) => { p.Close(); Playing.Remove(p); };
                p.MediaFailed += (s, e) => { p.Close(); Playing.Remove(p); };
                p.Open(new Uri(file));
                p.Play();
                Playing.Add(p);
            });
            return "재생: " + Path.GetFileNameWithoutExtension(file);
        }

        public static string StopAll()
        {
            System.Windows.Application.Current.Dispatcher.Invoke(StopAllCore);
            return "소리 모두 멈춤";
        }

        static void StopAllCore()
        {
            foreach (var p in Playing) { try { p.Stop(); p.Close(); } catch { } }
            Playing.Clear();
        }
    }
}
