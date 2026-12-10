using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace DisplayPrompt
{
    public enum DisplayMode { PcOnly, Mirror, Extend, SecondOnly, Unknown }

    /// <summary>Wraps the same Windows API that Win+P uses (SetDisplayConfig topologies).</summary>
    public static class DisplayManager
    {
        private const uint QDC_ALL_PATHS = 0x1;
        private const uint QDC_ONLY_ACTIVE_PATHS = 0x2;
        private const uint QDC_DATABASE_CURRENT = 0x4;

        private const uint SDC_TOPOLOGY_INTERNAL = 0x1;
        private const uint SDC_TOPOLOGY_CLONE = 0x2;
        private const uint SDC_TOPOLOGY_EXTEND = 0x4;
        private const uint SDC_TOPOLOGY_EXTERNAL = 0x8;
        private const uint SDC_TOPOLOGY_SUPPLIED = 0x10;
        private const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20;
        private const uint SDC_VALIDATE = 0x40;
        private const uint SDC_APPLY = 0x80;
        private const uint SDC_SAVE_TO_DATABASE = 0x200;
        private const uint SDC_ALLOW_CHANGES = 0x400;
        private const uint SDC_ALLOW_PATH_ORDER_CHANGES = 0x2000;

        private const uint DISPLAYCONFIG_PATH_ACTIVE = 0x1;
        private const uint DISPLAYCONFIG_PATH_MODE_IDX_INVALID = 0xFFFFFFFF;
        private const uint DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE = 1;
        private const uint OUTPUT_TECHNOLOGY_INTERNAL = 0x80000000;

        /// <summary>
        /// After mirroring: a short note for the panel when some screens couldn't be mirrored, otherwise null.
        /// </summary>
        public static string LastMirrorNote { get; private set; }

        // Resolution the last mirror switch already used (Best quality in one step), or null
        private static string _mirrorResolution;

        /// <summary>Returns, and clears, the resolution the last mirror switch already applied.</summary>
        public static string TakeMirrorResolution()
        {
            string r = _mirrorResolution;
            _mirrorResolution = null;
            return r;
        }

        private const int ERROR_SUCCESS = 0;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;

        public static bool Apply(DisplayMode mode)
        {
            uint topology;
            string fallbackArg;
            switch (mode)
            {
                case DisplayMode.PcOnly:     topology = SDC_TOPOLOGY_INTERNAL; fallbackArg = "/internal"; break;
                case DisplayMode.Mirror:     topology = SDC_TOPOLOGY_CLONE;    fallbackArg = "/clone";    break;
                case DisplayMode.Extend:     topology = SDC_TOPOLOGY_EXTEND;   fallbackArg = "/extend";   break;
                case DisplayMode.SecondOnly: topology = SDC_TOPOLOGY_EXTERNAL; fallbackArg = "/external"; break;
                default: return false;
            }

            if (mode == DisplayMode.Mirror) { LastMirrorNote = null; _mirrorResolution = null; }

            // Already in that mode: don't make the screens go black for nothing
            if (GetCurrentMode() == mode)
            {
                Log.Write($"Already in {mode} - no switch needed");
                return true;
            }

            if (mode == DisplayMode.Mirror)
            {
                LastMirrorNote = null;
                _mirrorResolution = null;

                // Best quality: work out the resolution first so the screens switch only once
                int w = 0, h = 0;
                if (AppSettings.BestQuality && DisplayLayout.GetBestCommonResolution(out w, out h))
                    Log.Write($"Best common resolution: {w} x {h}");
                else
                    w = h = 0;

                if (MirrorAll((uint)w, (uint)h)) return true;
                Log.Write("Mirror-all not possible - using Windows' standard duplicate");
            }

            int result = SetDisplayConfig(0, null, 0, null, SDC_APPLY | topology);
            if (result == ERROR_SUCCESS)
            {
                if (mode == DisplayMode.Mirror) NoteUnmirroredScreens();
                return true;
            }

            // Fallback: Windows' built-in switcher
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "DisplaySwitch.exe"), fallbackArg)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                }))
                {
                    p?.WaitForExit(5000);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static DisplayMode GetCurrentMode()
        {
            // Work it out from the screens that are on, so a three-screen mirror counts as mirroring
            // and a partial one (two mirrored, one extended) does not.
            try
            {
                if (QueryWithModes(QDC_ONLY_ACTIVE_PATHS, out var active, out _) && active.Length > 0)
                {
                    int sources = active.Select(SourceKey).Distinct().Count();
                    if (active.Length == 1)
                        return active[0].targetInfo.outputTechnology == OUTPUT_TECHNOLOGY_INTERNAL
                            ? DisplayMode.PcOnly : DisplayMode.SecondOnly;
                    if (sources == 1) return DisplayMode.Mirror;
                    if (sources == active.Length) return DisplayMode.Extend;
                    return DisplayMode.Unknown; // some mirrored, some extended
                }
            }
            catch { }

            try
            {
                if (!Query(QDC_DATABASE_CURRENT, out _, out uint topology)) return DisplayMode.Unknown;
                switch (topology)
                {
                    case SDC_TOPOLOGY_INTERNAL: return DisplayMode.PcOnly;
                    case SDC_TOPOLOGY_CLONE:    return DisplayMode.Mirror;
                    case SDC_TOPOLOGY_EXTEND:   return DisplayMode.Extend;
                    case SDC_TOPOLOGY_EXTERNAL: return DisplayMode.SecondOnly;
                    default:                    return DisplayMode.Unknown;
                }
            }
            catch
            {
                return DisplayMode.Unknown;
            }
        }

        /// <summary>Number of physically connected displays (active or not).</summary>
        public static int GetConnectedDisplayCount()
        {
            try
            {
                if (!Query(QDC_ALL_PATHS, out var paths, out _)) return 0;
                var seen = new HashSet<string>();
                foreach (var p in paths)
                {
                    if (p.targetInfo.targetAvailable == 0) continue;
                    seen.Add($"{p.targetInfo.adapterId.HighPart}:{p.targetInfo.adapterId.LowPart}:{p.targetInfo.id}");
                }
                return seen.Count;
            }
            catch
            {
                return 0;
            }
        }

        // ---------- Mirror every screen ----------

        /// <summary>
        /// Windows' own "Duplicate" only mirrors two screens. This connects every connected
        /// screen to the main screen's picture. Returns false if Windows wouldn't accept it.
        /// </summary>
        private static bool MirrorAll(uint width, uint height)
        {
            try
            {
                if (!QueryWithModes(QDC_ONLY_ACTIVE_PATHS, out var active, out var modes) || active.Length == 0) return false;
                if (!QueryWithModes(QDC_ALL_PATHS, out var all, out _)) return false;

                // The main screen's picture (source): the active source positioned at 0,0
                var main = active.FirstOrDefault(p =>
                {
                    uint i = p.sourceInfo.modeInfoIdx;
                    return i < modes.Length && modes[i].infoType == DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE
                           && modes[i].positionX == 0 && modes[i].positionY == 0;
                });
                if (main.sourceInfo.adapterId.LowPart == 0 && main.sourceInfo.adapterId.HighPart == 0 && main.flags == 0)
                    main = active[0];

                // Every connected screen
                var targets = all.Where(p => p.targetInfo.targetAvailable != 0)
                                 .GroupBy(TargetKey).Select(g => g.First()).ToList();

                var paths = new List<DISPLAYCONFIG_PATH_INFO>();
                int cannot = 0;
                foreach (var t in targets)
                {
                    // A route from the main picture to this screen (only exists on the same graphics adapter)
                    var match = all.Where(p => SameLuid(p.sourceInfo.adapterId, main.sourceInfo.adapterId)
                                               && p.sourceInfo.id == main.sourceInfo.id
                                               && TargetKey(p) == TargetKey(t)).ToList();
                    if (match.Count == 0) { cannot++; continue; }

                    var path = match[0];
                    path.flags = DISPLAYCONFIG_PATH_ACTIVE;
                    path.sourceInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                    path.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                    paths.Add(path);
                }

                Log.Write($"Mirror all: {targets.Count} screens connected, {paths.Count} can share the main picture");
                if (paths.Count < 2) return false;

                var arr = paths.ToArray();

                // One step: mirror at the chosen resolution (main picture's size supplied, Windows fills the rest)
                if (width > 0 && height > 0)
                {
                    var withMode = paths.ToArray();
                    for (int i = 0; i < withMode.Length; i++) withMode[i].sourceInfo.modeInfoIdx = 0;
                    var srcMode = new DISPLAYCONFIG_MODE_INFO
                    {
                        infoType = DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE,
                        id = main.sourceInfo.id,
                        adapterId = main.sourceInfo.adapterId,
                        sourceWidth = width,
                        sourceHeight = height,
                        pixelFormat = 4, // 32 bits per pixel
                        positionX = 0,
                        positionY = 0
                    };
                    var modeArr = new[] { srcMode };
                    uint f1 = SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE;
                    int v1 = SetDisplayConfig((uint)withMode.Length, withMode, 1, modeArr, f1 | SDC_VALIDATE);
                    if (v1 == ERROR_SUCCESS &&
                        SetDisplayConfig((uint)withMode.Length, withMode, 1, modeArr, f1 | SDC_APPLY) == ERROR_SUCCESS)
                    {
                        _mirrorResolution = $"{width} × {height}";
                        Log.Write($"Mirror all: applied in one step at {width} x {height}");
                        SetNote(cannot);
                        return true;
                    }
                    Log.Write($"Mirror all: one-step switch at {width} x {height} not accepted ({v1}) - using two steps");
                }

                uint[] attempts =
                {
                    SDC_TOPOLOGY_SUPPLIED | SDC_ALLOW_PATH_ORDER_CHANGES,
                    SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE
                };
                foreach (uint f in attempts)
                {
                    int v = SetDisplayConfig((uint)arr.Length, arr, 0, null, f | SDC_VALIDATE);
                    if (v != ERROR_SUCCESS) { Log.Write($"Mirror all: flags 0x{f:X} rejected ({v})"); continue; }

                    int r = SetDisplayConfig((uint)arr.Length, arr, 0, null, f | SDC_APPLY);
                    if (r != ERROR_SUCCESS) { Log.Write($"Mirror all: flags 0x{f:X} failed to apply ({r})"); continue; }

                    Log.Write($"Mirror all: applied with flags 0x{f:X}");
                    SetNote(cannot);
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Log.Write("Mirror all failed: " + ex.Message);
                return false;
            }
        }

        private static void SetNote(int cannot)
        {
            if (cannot > 0)
                LastMirrorNote = cannot == 1
                    ? "1 screen can't be mirrored by this graphics hardware, so it shows as an extra screen."
                    : $"{cannot} screens can't be mirrored by this graphics hardware, so they show as extra screens.";
        }

        /// <summary>After Windows' standard duplicate, note any connected screen that isn't mirrored.</summary>
        private static void NoteUnmirroredScreens()
        {
            try
            {
                System.Threading.Thread.Sleep(500);
                if (!QueryWithModes(QDC_ONLY_ACTIVE_PATHS, out var active, out _) || active.Length == 0) return;
                var biggestGroup = active.GroupBy(SourceKey).Max(g => g.Count());
                int left = GetConnectedDisplayCount() - biggestGroup;
                if (left > 0)
                    LastMirrorNote = left == 1
                        ? "1 screen couldn't be mirrored, so it shows as an extra screen."
                        : $"{left} screens couldn't be mirrored, so they show as extra screens.";
            }
            catch { }
        }

        private static string SourceKey(DISPLAYCONFIG_PATH_INFO p) =>
            $"{p.sourceInfo.adapterId.HighPart}:{p.sourceInfo.adapterId.LowPart}:{p.sourceInfo.id}";

        private static string TargetKey(DISPLAYCONFIG_PATH_INFO p) =>
            $"{p.targetInfo.adapterId.HighPart}:{p.targetInfo.adapterId.LowPart}:{p.targetInfo.id}";

        private static bool SameLuid(LUID a, LUID b) => a.LowPart == b.LowPart && a.HighPart == b.HighPart;

        private static bool QueryWithModes(uint flags, out DISPLAYCONFIG_PATH_INFO[] paths, out DISPLAYCONFIG_MODE_INFO[] modes)
        {
            paths = Array.Empty<DISPLAYCONFIG_PATH_INFO>();
            modes = Array.Empty<DISPLAYCONFIG_MODE_INFO>();
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (GetDisplayConfigBufferSizes(flags, out uint numPaths, out uint numModes) != ERROR_SUCCESS)
                    return false;
                var p = new DISPLAYCONFIG_PATH_INFO[numPaths];
                var m = new DISPLAYCONFIG_MODE_INFO[numModes];
                int r = QueryDisplayConfig(flags, ref numPaths, p, ref numModes, m, IntPtr.Zero);
                if (r == ERROR_SUCCESS)
                {
                    Array.Resize(ref p, (int)numPaths);
                    Array.Resize(ref m, (int)numModes);
                    paths = p;
                    modes = m;
                    return true;
                }
                if (r != ERROR_INSUFFICIENT_BUFFER) return false;
            }
            return false;
        }

        private static bool Query(uint flags, out DISPLAYCONFIG_PATH_INFO[] paths, out uint topology)
        {
            paths = Array.Empty<DISPLAYCONFIG_PATH_INFO>();
            topology = 0;

            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (GetDisplayConfigBufferSizes(flags, out uint numPaths, out uint numModes) != ERROR_SUCCESS)
                    return false;

                var p = new DISPLAYCONFIG_PATH_INFO[numPaths];
                var m = new DISPLAYCONFIG_MODE_INFO[numModes];

                int r = (flags & QDC_DATABASE_CURRENT) != 0
                    ? QueryDisplayConfigTopology(flags, ref numPaths, p, ref numModes, m, out topology)
                    : QueryDisplayConfig(flags, ref numPaths, p, ref numModes, m, IntPtr.Zero);

                if (r == ERROR_SUCCESS)
                {
                    Array.Resize(ref p, (int)numPaths);
                    paths = p;
                    return true;
                }
                if (r != ERROR_INSUFFICIENT_BUFFER) return false;
            }
            return false;
        }

        // ---------- Native ----------

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID { public uint LowPart; public int HighPart; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL { public uint Numerator; public uint Denominator; }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            public int targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        [StructLayout(LayoutKind.Explicit, Size = 64)]
        private struct DISPLAYCONFIG_MODE_INFO
        {
            [FieldOffset(0)] public uint infoType;
            [FieldOffset(4)] public uint id;
            [FieldOffset(8)] public LUID adapterId;
            // Source mode (when infoType == SOURCE): width, height, pixelFormat, position
            [FieldOffset(16)] public uint sourceWidth;
            [FieldOffset(20)] public uint sourceHeight;
            [FieldOffset(24)] public uint pixelFormat;
            [FieldOffset(28)] public int positionX;
            [FieldOffset(32)] public int positionY;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags,
            ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
            IntPtr currentTopologyId);

        [DllImport("user32.dll", EntryPoint = "QueryDisplayConfig")]
        private static extern int QueryDisplayConfigTopology(uint flags,
            ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
            out uint currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int SetDisplayConfig(uint numPathArrayElements, DISPLAYCONFIG_PATH_INFO[] pathArray,
            uint numModeInfoArrayElements, DISPLAYCONFIG_MODE_INFO[] modeInfoArray, uint flags);
    }
}
