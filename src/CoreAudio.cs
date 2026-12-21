using System;
using System.Runtime.InteropServices;

namespace LyricHUD
{
    /// <summary>系统主音量（WASAPI 端点音量），用来做"音量 +/-"而不用去模拟音量键。</summary>
    public static class CoreAudio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            int NotImpl1();
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            int NotImpl1(); int NotImpl2(); int NotImpl3(); int NotImpl4();
            int SetMasterVolumeLevelScalar(float fLevel, Guid pguidEventContext);
            int NotImpl5();
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int NotImpl6(); int NotImpl7(); int NotImpl8(); int NotImpl9();
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, Guid pguidEventContext);
            int GetMute(out bool pbMute);
        }

        static IAudioEndpointVolume GetVolume()
        {
            IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
            IMMDevice dev;
            enumerator.GetDefaultAudioEndpoint(0, 1, out dev);
            Guid iid = typeof(IAudioEndpointVolume).GUID;
            object o;
            dev.Activate(ref iid, 23, IntPtr.Zero, out o);
            return (IAudioEndpointVolume)o;
        }

        public static float GetVolumeScalar()
        {
            try
            {
                float v;
                GetVolume().GetMasterVolumeLevelScalar(out v);
                return v;
            }
            catch { return -1f; }
        }

        /// <summary>按步长调整主音量（0..1），返回调整后的值；失败返回 -1。</summary>
        public static float Step(float delta)
        {
            try
            {
                IAudioEndpointVolume vol = GetVolume();
                float cur;
                vol.GetMasterVolumeLevelScalar(out cur);
                float next = cur + delta;
                if (next < 0f) next = 0f;
                if (next > 1f) next = 1f;
                vol.SetMasterVolumeLevelScalar(next, Guid.Empty);
                return next;
            }
            catch { return -1f; }
        }
    }
}
