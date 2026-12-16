using System.Runtime.InteropServices;

namespace ReMakePlacePlugin.Preview;

[StructLayout(LayoutKind.Explicit)]
public struct BgObjectEx
{
    [FieldOffset(0xC0)] public uint RenderType;
    
    /// <summary>
    /// Used by Window objects, this represents how bright they are.
    /// 0 = no light, 255 = fully lit.
    /// Also set by BgPartsLayoutInstance_vf40
    /// </summary>
    [FieldOffset(0xCD)] public byte Lightness;
}