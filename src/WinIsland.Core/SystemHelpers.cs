using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WinIsland.Core
{
    /// <summary>Adds/removes the island from HKCU\...\Run.</summary>
    public static class StartupManager
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "WinIsland";

        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, false))
                    return key?.GetValue(ValueName) != null;
            }
            catch
            {
                return false;
            }
        }

        public static void SetEnabled(bool enabled, string islandExePath)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (enabled)
                        key.SetValue(ValueName, "\"" + islandExePath + "\"");
                    else if (key.GetValue(ValueName) != null)
                        key.DeleteValue(ValueName, false);
                }
            }
            catch (Exception ex)
            {
                AppPaths.Log("Startup registration failed: " + ex.Message);
            }
        }
    }

    public struct PixelRect
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
        public override string ToString() => $"{Width}x{Height} at ({Left},{Top})";
    }

    public sealed class MonitorDescriptor
    {
        public IntPtr Handle;
        public string DeviceName;
        public PixelRect Bounds;
        public PixelRect WorkArea;
        public bool IsPrimary;
    }

    /// <summary>Enumerates displays in physical pixels. Index 0 is always the primary display.</summary>
    public static class MonitorHelper
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEX
        {
            public int cbSize;
            public PixelRect rcMonitor;
            public PixelRect rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref PixelRect rect, IntPtr data);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);

        public static List<MonitorDescriptor> GetMonitors()
        {
            var list = new List<MonitorDescriptor>();
            try
            {
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref PixelRect r, IntPtr d) =>
                {
                    var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                    if (GetMonitorInfo(h, ref info))
                    {
                        list.Add(new MonitorDescriptor
                        {
                            Handle = h,
                            DeviceName = info.szDevice,
                            Bounds = info.rcMonitor,
                            WorkArea = info.rcWork,
                            IsPrimary = (info.dwFlags & 1) != 0,
                        });
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                AppPaths.Log("Monitor enumeration failed: " + ex.Message);
            }

            list.Sort((a, b) =>
            {
                if (a.IsPrimary != b.IsPrimary) return a.IsPrimary ? -1 : 1;
                int c = a.Bounds.Left.CompareTo(b.Bounds.Left);
                return c != 0 ? c : a.Bounds.Top.CompareTo(b.Bounds.Top);
            });
            return list;
        }

        public static MonitorDescriptor Get(int index)
        {
            var all = GetMonitors();
            if (all.Count == 0) return null;
            if (index < 0 || index >= all.Count) index = 0;
            return all[index];
        }
    }
}
