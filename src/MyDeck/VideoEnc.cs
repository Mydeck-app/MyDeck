using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Vortice.Direct3D11;
using Vortice.MediaFoundation;

namespace MyDeck
{
    /// 그래픽카드 H.264 압축기 (윈도우 Media Foundation 하드웨어 인코더: NVENC · AMF · 퀵싱크)
    /// 그래픽카드 안의 NV12 그림을 받아 H.264 한 장(Annex B)을 돌려줌. B 프레임 없음 · 지연 적게 · 비트레이트는 쓰는 중에도 바꿈
    sealed unsafe class VideoEnc : IDisposable
    {
        static readonly Guid H264 = new("34363248-0000-0010-8000-00AA00389B71");
        static readonly Guid NV12 = new("3231564E-0000-0010-8000-00AA00389B71");
        static readonly Guid AdapterLuid = new("1d39518c-e220-4da8-a07f-ba172552d6b1");   // MFT_ENUM_ADAPTER_LUID
        static readonly Guid LowLatencyAttr = new("9c27891a-ed7a-40e1-88e8-b22727a024ee"); // MF_LOW_LATENCY · CODECAPI_AVLowLatencyMode
        static readonly Guid RateMode = new("1c0608e9-370c-4710-8a58-cb6181c42423");
        static readonly Guid MeanBitRate = new("f7222374-2144-4815-b550-a37f8e12ee52");
        static readonly Guid GopSize = new("95f31b26-95a4-41aa-9303-246a7fc6eef1");
        static readonly Guid BCount = new("8d390aac-dc5c-4200-b57f-814d04babab2");
        static readonly Guid ForceKey = new("398c1b98-8353-475a-9ef2-8f265d260345");
        static readonly Guid IID_ICodecAPI = new("901db4c7-31ce-41a2-85dc-8fa0bf41b8da");
        static int _started;

        readonly IMFTransform _t;
        readonly IMFDXGIDeviceManager _mgr;
        readonly IntPtr _gen, _codec;   // IMFMediaEventGenerator · ICodecAPI (직접 부름)
        readonly IMFActivate _act;
        int _need;   // 받을 준비가 된 칸 수
        long _ts;
        public readonly int W, H;
        public readonly string Name;
        public int Kbps { get; private set; }

        /// 이 그래픽카드(회사 번호 vendor) 것부터 하드웨어 H.264 인코더를 하나씩 켜 봄 (내장 + 외장 그래픽이면 둘 다 나옴)
        public static VideoEnc Create(ID3D11Device dev, uint vendor, int w, int h, int kbps)
        {
            if (Interlocked.Exchange(ref _started, 1) == 0) MediaFactory.MFStartup(false).CheckError();
            var inInfo = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = NV12 };
            var outInfo = new RegisterTypeInfo { GuidMajorType = MediaTypeGuids.Video, GuidSubtype = H264 };
            MediaFactory.MFTEnumEx(TransformCategoryGuids.VideoEncoder, (uint)(EnumFlag.EnumFlagHardware | EnumFlag.EnumFlagSortandfilter), inInfo, outInfo, out var arr, out var n);
            var acts = new List<IMFActivate>();
            try { for (int i = 0; i < n; i++) acts.Add(new IMFActivate(Marshal.ReadIntPtr(arr, i * IntPtr.Size))); }
            finally { if (arr != IntPtr.Zero) Marshal.FreeCoTaskMem(arr); }
            string ven = $"VEN_{vendor:X4}";
            acts.Sort((a, b) => Mine(b).CompareTo(Mine(a)));
            bool Mine(IMFActivate a) { try { return string.Equals(a.GetAllocatedString(TransformAttributeKeys.MftEnumHardwareVendorIdAttribute), ven, StringComparison.OrdinalIgnoreCase); } catch { return false; } }
            Exception last = new NotSupportedException("하드웨어 H.264 인코더 없음");
            VideoEnc ok = null;
            foreach (var a in acts)
            {
                if (ok != null || !Mine(a)) { a.Dispose(); continue; }   // 다른 그래픽카드 인코더는 이 그림을 못 받음
                try { ok = new VideoEnc(a, dev, w, h, kbps); }
                catch (Exception e) { last = e; try { a.ShutdownObject(); } catch { } a.Dispose(); }
            }
            return ok ?? throw last;
        }

        VideoEnc(IMFActivate act, ID3D11Device dev, int w, int h, int kbps)
        {
            W = w; H = h; Kbps = kbps; _act = act;
            try { Name = _act.GetAllocatedString(TransformAttributeKeys.MftFriendlyNameAttribute); } catch { Name = "?"; }
            _t = _act.ActivateObject<IMFTransform>();
            var at = _t.Attributes;
            at.Set(TransformAttributeKeys.TransformAsyncUnlock, 1u);
            try { at.Set(LowLatencyAttr, 1u); } catch { }

            _mgr = MediaFactory.MFCreateDXGIDeviceManager();
            _mgr.ResetDevice(dev).CheckError();
            _t.ProcessMessage((TMessageType)2 /* SET_D3D_MANAGER */, (UIntPtr)(ulong)_mgr.NativePointer);

            if (Marshal.QueryInterface(_t.NativePointer, typeof(IMFMediaEventGenerator).GUID, out _gen) < 0) throw new Exception("이벤트 못 받음");
            if (Marshal.QueryInterface(_t.NativePointer, IID_ICodecAPI, out _codec) < 0) _codec = IntPtr.Zero;
            Set(RateMode, 0);              // 고정 비트레이트 (망에 맞추기 쉬움)
            Set(MeanBitRate, (uint)kbps * 1000);
            Set(GopSize, 0x7fffffff);      // 키 프레임은 필요할 때만
            Set(BCount, 0);
            SetBool(LowLatencyAttr, true);

            using (var ot = MediaFactory.MFCreateMediaType())
            {
                ot.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                ot.Set(MediaTypeAttributeKeys.Subtype, H264);
                ot.Set(MediaTypeAttributeKeys.AvgBitrate, (uint)kbps * 1000);
                ot.Set(MediaTypeAttributeKeys.FrameSize, ((ulong)w << 32) | (uint)h);
                ot.Set(MediaTypeAttributeKeys.FrameRate, (60UL << 32) | 1);
                ot.Set(MediaTypeAttributeKeys.PixelAspectRatio, (1UL << 32) | 1);
                ot.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
                ot.Set(MediaTypeAttributeKeys.Mpeg2Profile, 77u);   // Main
                _t.SetOutputType(0, ot, 0);
            }
            using (var it = MediaFactory.MFCreateMediaType())
            {
                it.Set(MediaTypeAttributeKeys.MajorType, MediaTypeGuids.Video);
                it.Set(MediaTypeAttributeKeys.Subtype, NV12);
                it.Set(MediaTypeAttributeKeys.FrameSize, ((ulong)w << 32) | (uint)h);
                it.Set(MediaTypeAttributeKeys.FrameRate, (60UL << 32) | 1);
                it.Set(MediaTypeAttributeKeys.PixelAspectRatio, (1UL << 32) | 1);
                it.Set(MediaTypeAttributeKeys.InterlaceMode, 2u);
                _t.SetInputType(0, it, 0);
            }
            _t.ProcessMessage(TMessageType.MessageNotifyBeginStreaming, UIntPtr.Zero);
            _t.ProcessMessage(TMessageType.MessageNotifyStartOfStream, UIntPtr.Zero);
        }

        public void SetKbps(int kbps)
        {
            if (kbps == Kbps) return;
            Kbps = kbps; Set(MeanBitRate, (uint)kbps * 1000);
        }

        /// NV12 그림 한 장 → H.264 (Annex B). 키 프레임이면 key. 못 받으면 null
        public byte[] Encode(ID3D11Texture2D nv12, bool forceKey, out bool key)
        {
            key = false;
            // Thread.Sleep(1)은 윈도우에서 15ms쯤 자서 초당 장수가 깎임 → 짧게 양보하며 기다림
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (_need == 0) { if (!Pump(out _) && sw.ElapsedMilliseconds > 200) return null; if (_need == 0) Thread.Yield(); }
            if (forceKey) Set(ForceKey, 1);
            using (var buf = MediaFactory.MFCreateDXGISurfaceBuffer(typeof(ID3D11Texture2D).GUID, nv12, 0, false))
            using (var s = MediaFactory.MFCreateSample())
            {
                buf.CurrentLength = W * H * 3 / 2;
                s.AddBuffer(buf);
                s.SampleTime = _ts; s.SampleDuration = 166_667; _ts += 166_667;
                _t.ProcessInput(0, s, 0);
            }
            _need--;
            // 나온 걸 받음 (지연 적게 모드라 보통 몇 ms 안에)
            sw.Restart();
            while (true)
            {
                Pump(out var outBytes);
                if (outBytes != null) { key = IsKey(outBytes); return outBytes; }
                if (sw.ElapsedMilliseconds > 100) return Array.Empty<byte>();
                if (sw.ElapsedMilliseconds < 4) Thread.Yield(); else Thread.Sleep(1);
            }
        }

        // 쌓인 이벤트 처리. 하나라도 있었으면 true. 나온 그림이 있으면 outBytes
        bool Pump(out byte[] outBytes)
        {
            outBytes = null; bool any = false;
            while (true)
            {
                var getEvent = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)(*(*(IntPtr**)_gen + 3));
                IntPtr ep;
                int hr = getEvent(_gen, 1 /* NO_WAIT */, &ep);
                if (hr < 0) return any;   // MF_E_NO_EVENTS_AVAILABLE
                any = true;
                using var ev = new IMFMediaEvent(ep);
                int type = (int)ev.EventType;
                if (type == 601) _need++;                    // METransformNeedInput
                else if (type == 602) { var b = Output(); if (b != null) outBytes = outBytes == null ? b : Concat(outBytes, b); }   // METransformHaveOutput
            }
        }

        byte[] Output()
        {
            for (int tries = 0; tries < 3; tries++)
            {
                var odb = new OutputDataBuffer { StreamID = 0 };
                var r = _t.ProcessOutput(ProcessOutputFlags.None, 1, ref odb, out _);
                try
                {
                    if (r.Code == unchecked((int)0xC00D6D61))   // MF_E_TRANSFORM_STREAM_CHANGE: 나가는 형식 다시 정함
                    {
                        using var nt = _t.GetOutputAvailableType(0, 0);
                        _t.SetOutputType(0, nt, 0);
                        continue;
                    }
                    if (r.Failure || odb.Sample == null) return null;
                    using var cb = odb.Sample.ConvertToContiguousBuffer();
                    cb.Lock(out var p, out _, out var len);
                    try { var b = new byte[len]; Marshal.Copy(p, b, 0, len); return b; }
                    finally { cb.Unlock(); }
                }
                finally { odb.Sample?.Dispose(); odb.Events?.Dispose(); }
            }
            return null;
        }

        static byte[] Concat(byte[] a, byte[] b) { var r = new byte[a.Length + b.Length]; a.CopyTo(r, 0); b.CopyTo(r, a.Length); return r; }

        /// IDR(5) 또는 SPS(7) NAL이 있으면 키 프레임
        static bool IsKey(byte[] b)
        {
            for (int i = 0; i + 3 < b.Length; i++)
                if (b[i] == 0 && b[i + 1] == 0 && (b[i + 2] == 1 || (b[i + 2] == 0 && i + 4 < b.Length && b[i + 3] == 1)))
                {
                    int j = b[i + 2] == 1 ? i + 3 : i + 4;
                    int t = b[j] & 0x1f;
                    if (t == 5 || t == 7) return true;
                    i = j;
                }
            return false;
        }

        // ICodecAPI::SetValue (vtable 9). VARIANT: vt + 예약 6바이트 + 값
        [StructLayout(LayoutKind.Explicit, Size = 24)] struct VARIANT { [FieldOffset(0)] public ushort vt; [FieldOffset(8)] public uint ui4; [FieldOffset(8)] public short b; }
        void Set(Guid api, uint v)
        {
            if (_codec == IntPtr.Zero) return;
            var var = new VARIANT { vt = 19 /* VT_UI4 */, ui4 = v };
            var f = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, VARIANT*, int>)(*(*(IntPtr**)_codec + 9));
            f(_codec, &api, &var);
        }
        void SetBool(Guid api, bool v)
        {
            if (_codec == IntPtr.Zero) return;
            var var = new VARIANT { vt = 11 /* VT_BOOL */, b = (short)(v ? -1 : 0) };
            var f = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, VARIANT*, int>)(*(*(IntPtr**)_codec + 9));
            f(_codec, &api, &var);
        }

        public void Dispose()
        {
            try { _t.ProcessMessage(TMessageType.MessageNotifyEndOfStream, UIntPtr.Zero); } catch { }
            try { _t.ProcessMessage(TMessageType.MessageCommandFlush, UIntPtr.Zero); } catch { }
            try { _t.ProcessMessage((TMessageType)2, UIntPtr.Zero); } catch { }
            if (_gen != IntPtr.Zero) Marshal.Release(_gen);
            if (_codec != IntPtr.Zero) Marshal.Release(_codec);
            try { _t.Dispose(); } catch { }
            try { _act.ShutdownObject(); _act.Dispose(); } catch { }
            try { _mgr.Dispose(); } catch { }
        }
    }
}
