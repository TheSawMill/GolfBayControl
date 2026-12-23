using System.Runtime.InteropServices;

namespace GolfBayControl.Core;

/// <summary>Windows "Connecting and Configuring Displays" (CCD) interop.</summary>
internal static class DisplayNative
{
    public const uint QDC_ALL_PATHS = 0x1, QDC_ONLY_ACTIVE_PATHS = 0x2, QDC_VIRTUAL_MODE_AWARE = 0x10;

    public const uint SDC_USE_SUPPLIED = 0x20, SDC_VALIDATE = 0x40, SDC_APPLY = 0x80,
        SDC_SAVE_TO_DATABASE = 0x200, SDC_ALLOW_CHANGES = 0x400, SDC_VIRTUAL_MODE_AWARE = 0x8000;

    public const uint PATH_ACTIVE = 0x1, MODE_SOURCE = 1;
    public const uint INVALID_INDEX = 0xFFFFFFFF;
    private const int ERROR_INSUFFICIENT_BUFFER = 122;

    [StructLayout(LayoutKind.Sequential)]
    public struct Luid { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PathSource
    {
        public Luid AdapterId; public uint Id;
        /// <summary>Mode index, or (virtual mode aware) clone group in the low word and mode index in the high word.</summary>
        public uint ModeIndex;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PathTarget
    {
        public Luid AdapterId; public uint Id; public uint ModeIndex;
        public uint OutputTechnology, Rotation, Scaling, RefreshNumerator, RefreshDenominator, ScanLineOrdering;
        public int Available; public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PathInfo { public PathSource Source; public PathTarget Target; public uint Flags; }

    /// <summary>The union is 48 bytes; only the source-mode members are ever read.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    public struct ModeInfo
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(4)] public uint Id;
        [FieldOffset(8)] public Luid AdapterId;
        [FieldOffset(16)] public int Width;
        [FieldOffset(20)] public int Height;
        [FieldOffset(28)] public int X;
        [FieldOffset(32)] public int Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetName
    {
        public int Type, Size; public Luid AdapterId; public uint Id;
        public uint Flags, OutputTechnology; public ushort ManufactureId, ProductCodeId; public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
    }

    [DllImport("user32.dll")] private static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [DllImport("user32.dll")] private static extern int QueryDisplayConfig(uint flags, ref uint pathCount,
        [Out] PathInfo[] paths, ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topologyId);
    [DllImport("user32.dll")] public static extern int SetDisplayConfig(uint pathCount, PathInfo[] paths,
        uint modeCount, ModeInfo[]? modes, uint flags);
    [DllImport("user32.dll")] private static extern int DisplayConfigGetDeviceInfo(ref TargetName request);

    public static (PathInfo[] Paths, ModeInfo[] Modes) Query(uint flags)
    {
        // The configuration can grow between the two calls, so retry on a short buffer.
        for (int attempt = 0; ; attempt++)
        {
            Check(GetDisplayConfigBufferSizes(flags, out uint pathCount, out uint modeCount), "read the display list");
            var paths = new PathInfo[pathCount];
            var modes = new ModeInfo[modeCount];
            int rc = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (rc == ERROR_INSUFFICIENT_BUFFER && attempt < 5) continue;
            Check(rc, "read the display layout");
            return (paths[..(int)pathCount], modes[..(int)modeCount]);
        }
    }

    public static (string Name, string DevicePath) GetTargetName(in PathTarget target)
    {
        var request = new TargetName
        {
            Type = 2, Size = Marshal.SizeOf<TargetName>(), AdapterId = target.AdapterId, Id = target.Id
        };
        return DisplayConfigGetDeviceInfo(ref request) == 0
            ? (request.FriendlyName ?? "", request.DevicePath ?? "")
            : ("", "");
    }

    public static void Check(int rc, string action)
    {
        if (rc != 0) throw new DisplayException($"Windows could not {action} (code {rc}).");
    }
}

public sealed class DisplayException(string message) : Exception(message);
