using System;
using System.Text;
using Dalamud.Utility.Signatures;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Group;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Housing;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Layer;
using LayoutTransform = FFXIVClientStructs.FFXIV.Client.LayoutEngine.Transform;
using CSLayoutWorld = FFXIVClientStructs.FFXIV.Client.LayoutEngine.LayoutWorld;

namespace ReMakePlacePlugin.Preview;

public unsafe class SharedGroupLayoutFunctions
{
    internal delegate SharedGroupLayoutInstance* CreateDelegate(ushort layerKey, int a2, LayoutTransform* transform, byte* path, byte* a5, bool active, uint objectIndex, uint a8, LayerManager* layerManager, HousingEventListener* eventListener);
    internal delegate SharedGroupLayoutInstance* DestroyDelegate(SharedGroupLayoutInstance** self, nint a2);
    internal delegate bool TryLoadMaterialDelegate(SharedGroupLayoutInstance* self, long slot, ushort key);
    internal delegate bool TryLoadSubMaterialDelegate(SharedGroupLayoutInstance* self, uint slot, ushort key, ushort subKey);
    internal delegate bool TryLoadAquariumDataDelegate(SharedGroupLayoutInstance* self, uint slot, ushort key, ushort size);
    internal delegate nint SetLightnessDelegate(SharedGroupLayoutInstance* self, ushort a2, float lightness);
    
    internal delegate SharedGroupLayoutInstance* WallSnapDelegate(nint housingLayoutController, SharedGroupLayoutInstance* group);
    internal delegate byte FloorSnapDelegate(nint housingLayoutController, SharedGroupLayoutInstance* group);
    
    [Signature("E8 ?? ?? ?? ?? 48 0F BF F3 48 8B C8")]
    internal CreateDelegate? CreateInternal = null;
    
    [Signature("E8 ?? ?? ?? ?? 33 C0 0F 57 C9")]
    internal DestroyDelegate? DestroyInternal = null;
    
    [Signature("E8 ?? ?? ?? ?? 8B D7 45 33 C9")]
    internal TryLoadMaterialDelegate? TryLoadMaterialInternal = null; // Hard to name, but uses the keys provided by VaseFlower sheet

    [Signature("E8 ?? ?? ?? ?? 41 0F B6 47 ?? 0F AB F8")]
    internal TryLoadSubMaterialDelegate? TryLoadSubMaterialInternal = null;

    [Signature("E8 ?? ?? ?? ?? EB ?? E8 ?? ?? ?? ?? 8B D7")]
    internal TryLoadAquariumDataDelegate? TryLoadAquariumDataInternal = null;
    
    [Signature("48 89 5C 24 ?? 56 48 83 EC ?? 48 8B D9 0F 29 74 24")]
    internal SetLightnessDelegate? SetLightnessInternal = null;
    
    [Signature("E8 ?? ?? ?? ?? 48 8B 8F ?? ?? ?? ?? 48 85 C9 74 ?? 0F B6 41 ?? A8 ?? 74 ?? 24 ?? 88 41 ?? 48 8B 43 ?? 80 78 ?? 00 74 ?? 48 8B 43 ?? 80 78 ?? 00 75 ?? 48 3B 58 ?? 75 ?? 48 8B D8 48 8B 40 ?? 80 78 ?? 00 74 ?? 48 8B D8 EB ?? ?? ?? ?? 48 8B D8 80 79 ?? 00 75 ?? 66 66 66 0F 1F 84 00")]
    internal WallSnapDelegate? WallSnapInternal = null;
    
    [Signature("E8 ?? ?? ?? ?? 48 8B 4B ?? 48 8B D7 ?? ?? ?? FF 90")]
    internal FloorSnapDelegate? FloorSnapInternal = null;
    
    public SharedGroupLayoutFunctions()
    {
        Svc.Hook.InitializeFromAttributes(this);
    }
    
    public SharedGroupLayoutInstance* Create(LayoutTransform transform, string path)
    {
        if (CreateInternal is null)
            throw new InvalidOperationException("CreateLayoutInstance sig was not found!");
        
        Span<byte> buffer = stackalloc byte[Encoding.UTF8.GetByteCount(path) + 1];
        int written = Encoding.UTF8.GetBytes(path, buffer);
        buffer[written] = 0;

        fixed (byte* pathPtr = buffer)
        {
            return CreateInternal(0xFFFF, 0, &transform, pathPtr, null, true, 0, 12, null, null);
        }
    }

    public SharedGroupLayoutInstance* Destroy(SharedGroupLayoutInstance* self)
    {
        if (DestroyInternal is null)
            throw new InvalidOperationException("Destroy sig was not found!");

        return DestroyInternal(&self, 0);
    }

    /// <summary>
    /// Loads material's onto an SGB. Namely; wallpapers, paintings, flowers, and fish prints.
    /// </summary>
    /// <param name="self">The group to load onto</param>
    /// <param name="slot">The child slot to load into</param>
    /// <param name="key">Key for the material, found via the VaseFlower sheet</param>
    /// <returns></returns>
    /// <exception cref="InvalidOperationException"></exception>
    public bool TryLoadMaterial(SharedGroupLayoutInstance* self, long slot, ushort key)
    {
        if (TryLoadMaterialInternal == null)
            throw new InvalidOperationException("TryLoadMaterial sig was not found!");
        
        return TryLoadMaterialInternal(self, slot, key);
    }

    public bool TryLoadSubMaterial(SharedGroupLayoutInstance* self, uint slot, ushort key, ushort subKey)
    {
        if (TryLoadSubMaterialInternal == null)
            throw new InvalidOperationException("TryLoadSubMaterial sig was not found!");
        
        return TryLoadSubMaterialInternal(self, slot, key, subKey);
    }

    public bool TryLoadAquariumData(SharedGroupLayoutInstance* self, uint slot, ushort key, ushort size)
    {
        if (TryLoadAquariumDataInternal == null)
            throw new InvalidOperationException("TryLoadAquariumData sig was not found!");
        
        return TryLoadAquariumDataInternal(self, slot, key, size);
    }

    public void SetLightness(SharedGroupLayoutInstance* self, ushort a2, float lightness)
    {
        if (SetLightnessInternal is null)
            throw new InvalidOperationException("SetLightness sig was not found!");
        
        SetLightnessInternal(self, a2, lightness);
    }

    public void WallSnap(SharedGroupLayoutInstance* self)
    {
        if (WallSnapInternal is null)
            throw new InvalidOperationException("WallSnap sig was not found!");

        IntPtr housingController = (nint)CSLayoutWorld.Instance() + 0x40;
        
        WallSnapInternal(housingController, self);
    }

    public void FloorSnap(SharedGroupLayoutInstance* self)
    {
        if (FloorSnapInternal is null)
            throw new InvalidOperationException("FloorSnap sig was not found!");
        
        IntPtr housingController = (nint)CSLayoutWorld.Instance() + 0x40;
        
        FloorSnapInternal(housingController, self);
    }
}
