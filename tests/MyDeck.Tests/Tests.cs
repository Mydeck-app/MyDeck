using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using MyDeck;
using Xunit;

namespace MyDeck.Tests
{
    // 설정 · data 폴더는 테스트 실행 폴더 옆(bin\...\data)에 생김. 같은 폴더를 쓰므로 한 줄로 차례대로
    [CollectionDefinition("data", DisableParallelization = true)] public class DataCollection { }

    [Collection("data")]
    public class StoreTests
    {
        static void Clean()
        {
            foreach (var f in new[] { Paths.Config, Paths.Config + ".tmp", Paths.Config + ".broken", Paths.Tokens, Paths.Tokens + ".tmp" })
                if (File.Exists(f)) File.Delete(f);
            var b = Path.Combine(Paths.Data, "backups");
            if (Directory.Exists(b)) Directory.Delete(b, true);
        }

        [Fact]
        public void 새로_만든_설정은_검사를_통과하고_정리해도_그대로()
        {
            Clean();
            new Store();
            var c = Store.I.Get();
            Assert.Null(Store.Validate(c));
            Assert.False(Model.Normalize(c));   // 두 번째 정리는 바꿀 게 없음
        }

        [Fact]
        public void 깨진_설정은_최근_백업으로_되살림()
        {
            Clean();
            new Store();
            var good = Store.I.Get();
            good["settings"]!["marker"] = "백업본";
            var dir = Path.Combine(Paths.Data, "backups");
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "config-20990101-000000-auto.json"), good.ToJsonString());
            File.WriteAllText(Paths.Config, "{ 깨진 파일");
            new Store();
            Assert.Equal("백업본", Store.I.Settings.Str("marker"));
            Assert.True(File.Exists(Paths.Config + ".broken"));
            Assert.Equal("백업본", JsonNode.Parse(File.ReadAllText(Paths.Config))!["settings"]!.Str("marker"));
        }

        [Fact]
        public void 빈_설정_파일도_되살림()
        {
            Clean();
            new Store();
            var good = Store.I.Get(); good["settings"]!["marker"] = "tmp본";
            File.WriteAllText(Paths.Config + ".tmp", good.ToJsonString());
            File.WriteAllText(Paths.Config, "");
            new Store();
            Assert.Equal("tmp본", Store.I.Settings.Str("marker"));
        }

        [Fact]
        public void 다른_곳에서_먼저_저장하면_충돌()
        {
            Clean();
            new Store();
            var a = Store.I.Get(); var b = Store.I.Get();
            Assert.True(Store.I.Save(a, a.Int("version")).ok);
            var (ok, _, err) = Store.I.Save(b, b.Int("version"));
            Assert.False(ok); Assert.Equal("conflict", err);
        }

        [Fact]
        public void PC쪽_작은_수정은_충돌이_나도_다시_적용됨()
        {
            Clean();
            new Store();
            int v = Store.I.Version;
            Store.I.Mutate(c => c["settings"]!["marker"] = "PC");
            Assert.Equal("PC", Store.I.Settings.Str("marker"));
            Assert.Equal(v + 1, Store.I.Version);
        }

        [Fact]
        public void 잘못된_설정은_거절()
        {
            Assert.NotNull(Store.Validate(null));
            Assert.NotNull(Store.Validate(new JsonObject()));
            Assert.NotNull(Store.Validate(new JsonObject { ["settings"] = new JsonObject(), ["devices"] = new JsonArray(), ["profiles"] = new JsonArray() }));
        }

        [Fact]
        public void 안전하게_쓰기는_임시_파일을_남기지_않음()
        {
            var f = Path.Combine(Paths.Data, "write-test.json");
            Store.WriteText(f, "{\"a\":1}");
            Store.WriteText(f, "{\"a\":2}");
            Assert.Equal("{\"a\":2}", File.ReadAllText(f));
            Assert.False(File.Exists(f + ".tmp"));
            File.Delete(f);
        }
    }

    public class IconSweepTests
    {
        [Fact]
        public void 안_쓰고_오래된_그림만_지움()
        {
            var dir = Path.Combine(Path.GetTempPath(), "mydeck-icons-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string F(string n, int daysOld) { var p = Path.Combine(dir, n); File.WriteAllText(p, "x"); File.SetLastWriteTime(p, DateTime.Now.AddDays(-daysOld)); return n; }
                var used = F(new string('a', 32) + ".png", 100);
                var oldUnused = F(new string('b', 32) + ".png", 100);
                var newUnused = F(new string('c', 32) + ".jpg", 2);
                var other = F("readme.txt", 100);
                var refs = IconSweep.Names(new[] { $"{{\"icon\":\"/icons/{used}\"}}" });
                Assert.Equal(1, IconSweep.Run(dir, refs, DateTime.Now));
                Assert.True(File.Exists(Path.Combine(dir, used)));
                Assert.False(File.Exists(Path.Combine(dir, oldUnused)));
                Assert.True(File.Exists(Path.Combine(dir, newUnused)));
                Assert.True(File.Exists(Path.Combine(dir, other)));
            }
            finally { Directory.Delete(dir, true); }
        }
    }

    public class NetTests
    {
        [Theory]
        [InlineData("192.168.0.1", true)]
        [InlineData("10.1.2.3", true)]
        [InlineData("172.20.0.1", true)]
        [InlineData("127.0.0.1", true)]
        [InlineData("100.100.1.1", true)]   // Tailscale
        [InlineData("169.254.1.1", true)]
        [InlineData("0.0.0.0", true)]
        [InlineData("::1", true)]
        [InlineData("fe80::1", true)]
        [InlineData("8.8.8.8", false)]
        [InlineData("140.82.112.3", false)]
        [InlineData("2606:4700::1111", false)]
        public void 그림_받기는_공개_주소로만(string ip, bool blocked) => Assert.Equal(blocked, SiteIcon.IsPrivate(IPAddress.Parse(ip)));

        [Theory]
        [InlineData("localhost:8787", true)]
        [InlineData("192.168.0.5:8787", true)]
        [InlineData("[::1]:8787", true)]
        [InlineData("evil.example.com:8787", false)]   // DNS 리바인딩 막기
        [InlineData("", false)]
        public void 접속_주소_검사(string host, bool ok) => Assert.Equal(ok, Server.HostOk(host));
    }

    public class UpdaterTests
    {
        [Theory]
        [InlineData("v1.2.3", "1.2.3")]
        [InlineData("1.1", "1.1.0")]
        [InlineData("release-v2.0.10", "2.0.10")]
        public void 버전_읽기(string tag, string want) => Assert.Equal(Version.Parse(want), Updater.ParseVer(tag));

        [Fact]
        public void 버전이_없으면_null() => Assert.Null(Updater.ParseVer("latest"));
    }

    public class FlowTests
    {
        [Fact]
        public void 답을_못_받은_장이_많으면_더_안_보냄()
        {
            var f = new Pad.Flow();
            int n = 0;
            while (f.CanSend(false) && n < 100) { f.Sent(1000, false); n++; }
            Assert.InRange(n, 2, 4);   // JPEG: 2~4장까지
            for (int i = 0; i < n; i++) f.Ack();   // 다 받으면 다시 보냄
            Assert.True(f.CanSend(false));
        }

        [Fact]
        public void 잃어버리면_속도를_낮춤()
        {
            var f = new Pad.Flow();
            int before = f.Kbps;
            f.Sent(1000, false);
            f.Lost();
            Assert.True(f.Kbps < before);
            Assert.InRange(f.FrameRate(1920 * 1080, true), 14, 60);
        }
    }
    public class DisplayTakeTests
    {
        static readonly DateTime T0 = new(2026, 1, 1);

        [Fact]
        public void PowerCycle_Zero_IsIgnored()
        {
            var k = "t1|18";
            Display.Take(k, 50, T0, () => true);
            Display.Take(k, 50, T0.AddSeconds(5), () => true);
            // 꺼져 있는 동안 0을 답함
            Display.Take(k, 0, T0.AddSeconds(10), () => false);
            Display.Take(k, 0, T0.AddSeconds(60), () => false);
            Assert.Equal(50, Display.Cached(k));
            // 켜지는 중: 전원은 켜짐인데 아직 0
            Display.Take(k, 0, T0.AddSeconds(65), () => true);
            Display.Take(k, 0, T0.AddSeconds(70), () => true);
            Display.Take(k, 50, T0.AddSeconds(75), () => true);
            Assert.Equal(50, Display.Cached(k));
        }

        [Fact]
        public void Gap_ThenZero_IsIgnored()
        {
            var k = "t2|18";
            Display.Take(k, 50, T0, () => true);
            Display.Take(k, 0, T0.AddSeconds(120), () => true);   // 한참 답 없다 0
            Display.Take(k, 0, T0.AddSeconds(125), () => true);
            Assert.Equal(50, Display.Cached(k));
        }

        [Fact]
        public void RealChanges_AreTaken()
        {
            var k = "t3|16";
            Display.Take(k, 50, T0, () => true);
            Display.Take(k, 70, T0.AddSeconds(5), () => true);
            Assert.Equal(70, Display.Cached(k));
            for (int s = 10; s <= 35; s += 5) Display.Take(k, 0, T0.AddSeconds(s), () => true);   // 진짜 0은 20초 뒤 반영
            Assert.Equal(0, Display.Cached(k));
        }
    }

    public class DevNameTests
    {
        [Theory]
        [InlineData("헤드폰(Razer BlackShark V2 Pro)", false, "BlackShark V2 Pro")]
        [InlineData("헤드폰(2- Razer BlackShark V2 Pro)", false, "BlackShark V2 Pro")]
        [InlineData("Razer BlackShark V2 Pro", false, "BlackShark V2 Pro")]
        [InlineData("마이크(HyperX QuadCast S)", true, "QuadCast S")]
        [InlineData("스피커(FiiO KA13)", false, "KA13")]
        [InlineData("스피커(FMA120)", false, "FMA120")]
        [InlineData("스피커(Realtek(R) Audio)", false, "스피커")]
        [InlineData("헤드폰(Realtek(R) Audio)", false, "헤드폰")]
        [InlineData("마이크(Realtek(R) Audio)", true, "마이크")]
        [InlineData("Realtek(R) Audio", true, "마이크")]
        [InlineData("Realtek(R) Audio", false, "스피커")]
        [InlineData("스테레오 믹스(Realtek(R) Audio)", true, "스테레오 믹스")]
        [InlineData("LG ULTRAGEAR(NVIDIA High Definition Audio)", false, "LG ULTRAGEAR")]
        [InlineData("스피커(Logitech USB Audio)", false, "Logitech USB Audio")]
        [InlineData("스피커(모르는회사 X1)", false, "모르는회사 X1")]
        [InlineData("스피커(Razer)", false, "Razer")]
        [InlineData("", false, "")]
        public void 짧은_이름(string full, bool cap, string want) => Assert.Equal(want, DevNames.Short(full, cap));

        [Fact]
        public void 같은_제품_둘이면_두번째에_번호()
        {
            var t = DevNames.Table(new[] { new Audio.Device("b", "헤드폰(2- Razer X)"), new Audio.Device("a", "헤드폰(Razer X)"), new Audio.Device("c", "스피커(FMA120)") }, false);
            Assert.Equal(("X", "X (2)", "FMA120"), (t["a"], t["b"], t["c"]));
            Assert.Equal("X", DevNames.Table(new[] { new Audio.Device("b", "헤드폰(2- Razer X)") }, false)["b"]);   // 하나만 있으면 번호 없음
        }

        [Fact]
        public void 이름이_똑같은_둘은_고유_번호로_구분()
        {
            var l = new List<Audio.Device> { new("{a}", "스피커(X)"), new("{b}", "스피커(X)") };
            var m = DevNames.Map(l, false, new[] { "{b}", "없는 장치" });
            Assert.Equal("X (2)", m.Str("{b}")); Assert.Equal("X", m.Str("스피커(X)")); Assert.Equal("없는 장치", m.Str("없는 장치"));
            Assert.Equal("{b}", DevNames.Find(l, "{b}").Id);
        }

        [Fact]
        public void 직접_적은_이름은_그대로()
        {
            var a = JsonNode.Parse("{\"type\":\"audioOut\",\"device\":\"헤드폰(Razer BlackShark V2 Pro)\"}");
            Assert.Equal("내 헤드폰", DevNames.Label("내 헤드폰", a));
            Assert.Equal("", DevNames.Label("", a));
            Assert.Equal("BlackShark V2 Pro", DevNames.Label("Razer BlackShark V", a));   // 예전에 자동으로 붙은 이름
        }

        [Fact]
        public void 긴_이름은_잘려도_끝_값은_남음()
        {
            double W(string s, double z) => s.Length * z;
            Assert.Equal(("짧음", 10.0), Labels.Fit("짧음", 10, 100, W));
            var (t, z) = Labels.Fit("BlackShark V2 Pro (2)", 10, 100, W);
            Assert.Equal(8, z); Assert.EndsWith("… (2)", t); Assert.True(W(t, z) <= 100);
            Assert.Equal("a\nb", Labels.Fit("a\nb", 10, 100, W).text);
        }
    }

    public class SwipeRuleTests
    {
        static double SpeedAt(int hz, double pxPerMs, double stopMs = 0)
        {
            var h = new List<(double x, double t)>();
            double step = 1000.0 / hz, t = 0;
            for (; t <= 200; t += step) SwipeRule.Add(h, t * pxPerMs, t);
            return SwipeRule.Speed(h, t - step + stopMs);
        }
        [Theory]
        [InlineData(60)]
        [InlineData(125)]
        [InlineData(1000)]
        [InlineData(8000)]
        public void 속도는_마우스_빠르기와_상관없음(int hz) => Assert.Equal(.5, SpeedAt(hz, .5), 2);
        [Fact]
        public void 멈췄다_떼면_속도_0() => Assert.Equal(0, SpeedAt(1000, .5, 150));
        [Theory]
        [InlineData(-100, 0, 1)]      // 넓은 판도 조금만 밀면
        [InlineData(100, 0, -1)]
        [InlineData(-60, 0, 0)]       // 덜 밀고 멈춤
        [InlineData(-30, -.5, 1)]     // 짧게 튕김
        [InlineData(-100, .5, 0)]     // 밀다가 되돌림
        public void 넘어가는_기준(double x, double v, int dir) => Assert.Equal(dir, SwipeRule.Dir(x, v, 1160, true, true));
        [Fact]
        public void 끝에서는_안_넘어감() { Assert.Equal(0, SwipeRule.Dir(-300, -1, 1160, true, false)); Assert.Equal(0, SwipeRule.Dir(300, 1, 1160, false, true)); }
    }

    public class MvPicTests
    {
        [Fact]
        public void 이름은_달마다_바뀌고_그림정리에_안_걸림()
        {
            var a = MvPic.NameOf("https://x/a.png", new DateTime(2026, 12, 1));
            Assert.Equal(a, MvPic.NameOf("https://x/a.png", new DateTime(2026, 12, 31)));
            Assert.NotEqual(a, MvPic.NameOf("https://x/a.png", new DateTime(2027, 1, 1)));
            Assert.Matches("^mv-[0-9a-f]{32}\\.png$", a);
        }
        [Fact]
        public void 큰_그림은_줄임()
        {
            using var bmp = new System.Drawing.Bitmap(900, 600);
            using var ms = new System.IO.MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
            using var o = new System.Drawing.Bitmap(new System.IO.MemoryStream(MvPic.Small(ms.ToArray())));
            Assert.Equal(256, o.Width); Assert.InRange(o.Height, 170, 171);
        }
        [Fact]
        public void https가_아니면_안_받음() { Assert.Equal("", MvPic.Get("")); Assert.Equal("", MvPic.Get("http://x/a.png")); Assert.Equal("", MvPic.Get("file:///c:/a.png")); }
    }

    public class SiteTileTests
    {
        static JsonObject T(int slot, int vol, bool muted = false, string pf = null, bool parked = false, string live = "OPEN")
        {
            var o = new JsonObject { ["slot"] = slot, ["vol"] = vol, ["muted"] = muted, ["parked"] = parked, ["live"] = live };
            if (pf != null) o["platform"] = pf;
            return o;
        }
        [Fact]
        public void 멀티뷰_칸도_사이트로()
        {
            var s = Site.Merge(null, new JsonArray(T(1, 10, live: "CLOSE"), T(2, 20, parked: true), T(3, 30, true, "chzzk"), T(4, 40, false, "chzzk"), T(5, 50, false, "soop")));
            Assert.Equal((2, 40), (s["chzzk"].Int("tabs"), s["chzzk"].Int("vol")));
            Assert.Equal((1, 50), (s["soop"].Int("tabs"), s["soop"].Int("vol")));
            Assert.Null(s["youtube"]);
        }
        [Fact]
        public void 일반_탭_볼륨이_먼저()
        {
            var s = Site.Merge(new JsonObject { ["chzzk"] = new JsonObject { ["tabs"] = 1, ["vol"] = 70, ["muted"] = false } }, new JsonArray(T(1, 30)));
            Assert.Equal((2, 70), (s["chzzk"].Int("tabs"), s["chzzk"].Int("vol")));
            Assert.Equal(30, s["soop"].Int("vol"));   // platform을 모르면 둘 다
        }
        [Fact]
        public void 켜진_칸이_없으면_그대로() => Assert.Null(Site.Merge(null, new JsonArray(T(1, -1), T(2, 20, live: "CLOSE"))));
    }

    public class DropRuleTests
    {
        // 한 줄 5칸, 두 줄. 버튼 있는 칸: A0 B1 C2 (3 빈칸) E4 F5 G6
        const string Start = "A0 B1 C2 E4 F5 G6";
        static string Drop(int from, int cell, double fx)
        {
            var m = new JsonObject();
            foreach (var t in Start.Split(' ')) m[t[1..]] = new JsonObject { ["id"] = t[..1] };
            var r = DropRule.At(cell, fx, from, p => p is >= 0 and < 10, p => m[p.ToString()] != null, (a, b) => a / 5 == b / 5);
            DropRule.Move(m, from, r.to, r.empty, r.swap);
            return string.Join(" ", m.OrderBy(x => int.Parse(x.Key)).Select(x => x.Value.Str("id") + x.Key));
        }
        [Theory]
        [InlineData(0, 2, .5, "C0 B1 A2 E4 F5 G6")]    // 가운데 = 맞바꿈
        [InlineData(6, 0, .5, "G0 B1 C2 E4 F5 A6")]
        [InlineData(0, 2, .1, "B0 A1 C2 E4 F5 G6")]    // B와 C 사이
        [InlineData(6, 1, .1, "A0 G1 B2 C3 E5 F6")]    // 끼운 뒤로 한 칸씩
        [InlineData(0, 2, .9, "B1 C2 A3 E4 F5 G6")]    // 옆이 빈 칸이면 빈 칸으로
        [InlineData(0, 3, .5, "B1 C2 A3 E4 F5 G6")]
        [InlineData(0, 1, .1, Start)]                    // 바로 옆 = 제자리
        [InlineData(0, 0, .5, Start)]
        public void 놓기(int from, int cell, double fx, string want)
        {
            Assert.Equal(want, Drop(from, cell, fx));
        }
        [Fact]
        public void 다른_화면에서_옴() =>
            Assert.Equal(((1, false, false), (1, false, true), (3, true, false), (9, false, true)),
                (At(1, .1), At(1, .5), At(2, .9), DropRule.At(9, .9, -1, p => p is >= 0 and < 10, p => true, (a, b) => a / 5 == b / 5)));
        static (int, bool, bool) At(int cell, double fx) => DropRule.At(cell, fx, -1, p => p is >= 0 and < 10, p => Start.Contains(p.ToString()), (a, b) => a / 5 == b / 5);
    }

    public class HelperTests
    {
        static string Source([System.Runtime.CompilerServices.CallerFilePath] string me = "") =>
            File.ReadAllText(Path.Combine(Path.GetDirectoryName(me)!, "..", "..", "src", "MyDeckHelper", "Program.cs"));

        [Fact]
        public void Protocol_Matches() => Assert.Contains($"Protocol = {AdminHelper.Protocol};", Source());

        /// 빠지면 배율 150% 모니터에서 커서가 엉뚱한 곳으로 튐
        [Fact]
        public void Helper_IsDpiAware() => Assert.Contains("SetProcessDpiAwarenessContext(-4);", Source());
    }

}
