# 探测：当前默认播放设备 + 各音频会话的音量/静音（用于排查"程序在跑但没声音"）
$code = @'
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AudioProbe
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    public class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDeviceEnumerator
    {
        int NotImpl_EnumAudioEndpoints();
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
        int GetState(out int pdwState);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IPropertyStore
    {
        int GetCount(out int cProps);
        int GetAt(int iProp, out PROPERTYKEY pkey);
        int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        int SetValue(ref PROPERTYKEY key, ref PROPVARIANT pv);
        int Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PROPERTYKEY { public Guid fmtid; public int pid; }

    [StructLayout(LayoutKind.Explicit)]
    public struct PROPVARIANT
    {
        [FieldOffset(0)] public short vt;
        [FieldOffset(8)] public IntPtr pointerValue;
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionManager2
    {
        int NotImpl1();
        int NotImpl2();
        int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionEnumerator
    {
        int GetCount(out int SessionCount);
        int GetSession(int SessionCount, out IAudioSessionControl Session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionControl
    {
        int GetState(out int pRetVal);
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        int GetGroupingParam(out Guid pRetVal);
        int SetGroupingParam(ref Guid overrideId, ref Guid eventContext);
        int RegisterAudioSessionNotification(IntPtr newNotifications);
        int UnregisterAudioSessionNotification(IntPtr newNotifications);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioSessionControl2
    {
        int GetState(out int pRetVal);
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string value, ref Guid eventContext);
        int GetGroupingParam(out Guid pRetVal);
        int SetGroupingParam(ref Guid overrideId, ref Guid eventContext);
        int RegisterAudioSessionNotification(IntPtr newNotifications);
        int UnregisterAudioSessionNotification(IntPtr newNotifications);
        int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        int GetProcessId(out int pRetVal);
        int IsSystemSoundsSession();
        int SetDuckingPreference(bool optOut);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ISimpleAudioVolume
    {
        int SetMasterVolume(float level, ref Guid eventContext);
        int GetMasterVolume(out float level);
        int SetMute(bool mute, ref Guid eventContext);
        int GetMute(out bool mute);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioMeterInformation
    {
        int GetPeakValue(out float peak);
    }

    public static class Probe
    {
        public static string DefaultEndpointName(out string id)
        {
            IMMDeviceEnumerator en = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
            IMMDevice dev;
            int rc = en.GetDefaultAudioEndpoint(0, 0, out dev);
            if (rc != 0) { id = ""; return "GetDefaultAudioEndpoint rc=" + rc; }
            dev.GetId(out id);
            IPropertyStore store;
            dev.OpenPropertyStore(0, out store);
            PROPERTYKEY key = new PROPERTYKEY();
            key.fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0");
            key.pid = 14;
            PROPVARIANT pv;
            store.GetValue(ref key, out pv);
            if (pv.vt == 31 && pv.pointerValue != IntPtr.Zero) return Marshal.PtrToStringUni(pv.pointerValue);
            return "(no name)";
        }

        public static string Sessions()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            IMMDeviceEnumerator en = (IMMDeviceEnumerator)(new MMDeviceEnumerator());
            IMMDevice dev;
            en.GetDefaultAudioEndpoint(0, 0, out dev);
            Guid iid = typeof(IAudioSessionManager2).GUID;
            object mgrObj;
            dev.Activate(ref iid, 23, IntPtr.Zero, out mgrObj);
            IAudioSessionManager2 mgr = (IAudioSessionManager2)mgrObj;
            IAudioSessionEnumerator list;
            mgr.GetSessionEnumerator(out list);
            int n;
            list.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IAudioSessionControl ctl;
                list.GetSession(i, out ctl);
                IAudioSessionControl2 c2 = (IAudioSessionControl2)ctl;
                int pid = 0;
                try { c2.GetProcessId(out pid); } catch { }
                string name = "";
                try { Process p = Process.GetProcessById(pid); name = p.ProcessName; } catch { }
                float vol = -1; bool muted = false;
                try
                {
                    ISimpleAudioVolume sv = (ISimpleAudioVolume)ctl;
                    sv.GetMasterVolume(out vol);
                    sv.GetMute(out muted);
                }
                catch { }
                int state = 0;
                try { ctl.GetState(out state); } catch { }
                // 采样 1.2 秒的峰值电平：>0 说明真的有音频数据流进混音器
                float peakMax = 0;
                try
                {
                    IAudioMeterInformation meter = (IAudioMeterInformation)ctl;
                    for (int k = 0; k < 60; k++)
                    {
                        float pk;
                        if (meter.GetPeakValue(out pk) == 0 && pk > peakMax) peakMax = pk;
                        System.Threading.Thread.Sleep(20);
                    }
                }
                catch { }
                sb.AppendLine(string.Format("pid={0} name={1} vol={2:0.00} muted={3} state={4} peak={5:0.000}",
                    pid, name, vol, muted, state, peakMax));
            }
            return sb.ToString();
        }
    }
}
'@
Add-Type -TypeDefinition $code -Language CSharp -ErrorAction Stop
$id = ""
$name = [AudioProbe.Probe]::DefaultEndpointName([ref]$id)
"默认播放设备: $name"
"设备 ID: $id"
"---- 会话 ----"
[AudioProbe.Probe]::Sessions()
