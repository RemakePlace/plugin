using System;
using System.Runtime.InteropServices;

namespace ReMakePlacePlugin.Preview;

[StructLayout(LayoutKind.Explicit, Size = 0xE0)]
public struct SharedGroupStainInfoEx
{
    [FieldOffset(0x00)] public PlacementType PlacementType;

    [FieldOffset(0x03)] public SnapFlags SnapFlags;
    
    [FieldOffset(0xC4)] public SharedGroupStainFlagsEx Flags;
}

public enum PlacementType : byte
{
    Chair = 12,
    Table = 13,
    Tabletop = 14,
    Wall = 15,
    Rug = 16,
    Yard = 17,
}

[Flags]
public enum SnapFlags : byte
{
    None = 0,
    NeedsSnap = 1 << 3
}

[Flags]
public enum SharedGroupStainFlagsEx
{
    None = 0,
    StainModified = 1 << 0,
    Phased = 1 << 6,
    WallSurface = 1 << 8,
    TableSurface = 1 << 9,
    Tabletop = 1 << 10,
    WallMount = 1 << 11
}