using System;
using System.Numerics;
using System.Threading;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Graphics;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Group;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Layer;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Node;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Common.Component.BGCollision;
using FFXIVClientStructs.Interop;
using ReMakePlacePlugin.Extensions;
using Task = System.Threading.Tasks.Task;

namespace ReMakePlacePlugin.Preview;

public class SharedGroup : IDisposable
{
    public Pointer<SharedGroupLayoutInstance> Data;
    private CancellationToken Token { get; init; }

    // Easy way to have unique IDs for every spawned object
    private static uint _idCounter;
    
    public uint Id { get; } = Interlocked.Increment(ref _idCounter);

    public Vector3 Position { get; set; } = Vector3.Zero;
    public Quaternion Rotation { get; set; } = Quaternion.Identity;
    public Vector3 Scale { get; set; } = Vector3.One;

    public byte? Stain { get; set; }

    public FurnitureRef Furniture { get; init; }
    public string Path => Furniture.Path;
    public ushort MaterialKey { get; init; }
    public bool Variant { get; init; }

    public SharedGroup(FurnitureRef furniture, CancellationToken token = new())
    {
        Furniture = furniture;
        
        if (!Svc.Data.FileExists(Path))
        {
            Svc.Log.Error($"SGB {Path} not found!");
            return;
        }
        
        Token = token;
    }

    public void Spawn()
    {
        if (!TryCreateSharedGroup()) return;
        UpdateTransform();
        
        Svc.Framework.Run(Init, Token);
    }

    private unsafe bool TryCreateSharedGroup()
    {
        Svc.Log.Verbose($"Attempting to create shared group {Path}");

        try
        {
            var transform = new FFXIVClientStructs.FFXIV.Client.LayoutEngine.Transform
            {
                Translation = Position,
                Rotation = Rotation,
                Scale = Scale
            };

            Data = Memory.SharedGroupLayoutFunctions.Create(transform, Path);
            return !Data.IsNull;
        }
        catch (Exception e)
        {
            Svc.Log.Error($"Failed to create shared group {Path}: {e}");
        }
        
        return false;
    }

    private async Task Init()
    {
        if (Token.IsCancellationRequested || Data.IsNull) return;
        
        while (!await Svc.Framework.Run(IsLoaded, Token))
        {
            if (Token.IsCancellationRequested || Data.IsNull) return;
            await Svc.Framework.DelayTicks(1, Token);
        }

        await Svc.Framework.Run(OnLoad, Token);
    }

    private void OnLoad()
    {
        ThreadSafety.AssertMainThread("Attempted to load SGL off thread!");
        UpdateTransform();
        StartStainTask();
        FixFlags();

        // Lil example for loading aquarium stuff.
        // if (Path.Contains("fun_b0_m0655"))
        // {
        //     LoadAquariumData(0, 2, 3); // Slot 0 = water type
        //     LoadAquariumData(1, 5, 3); // Slot 1 = Accessory/Trim model
        //     LoadAquariumData(2, 116, 3); // Slot 2-5 Fishies
        //     LoadAquariumData(3, 578, 0);
        // }
    }

    private unsafe bool IsLoaded()
    {
        return !Data.IsNull && Data.Value->IsPrimaryReady() && Data.Value->StainInfo != null;
    }

    public unsafe void UpdateTransform()
    {
        if (Data.IsNull) return;
        FFXIVClientStructs.FFXIV.Client.LayoutEngine.Transform* transform = Data.Value->GetTransformImpl();

        if (transform == null) return;
        transform->Translation = Position;
        transform->Rotation = Rotation;
        transform->Scale = Scale;
        
        Data.Value->SetActive(true); // Doing this specifically fixes mannequin models not spawning- however if it causes issues down the road we may have to remove this line
        Data.Value->SetTransformImpl(transform);
        ToggleVariant(); // seems you need to apply this after updating transform
        
        // MakeSafe();
    }

    private unsafe void MakeSafe()
    {
        Data.Value->SetColliderActive(false);

        MakeDoorSafe(Data.Value->ActionController1);
        MakeDoorSafe(Data.Value->ActionController2);
        
        // Some notes on this masking approach:
        // - Preview furniture will cause pumps / snapping to occur with real furniture
        // - Some furniture just... still interacts with the player.
        // SetCollisionMask(MaterialFlag.PlayerCollision | MaterialFlag.CameraCollision); // Very risky, needs extensive testing to make sure this is safe!

        foreach (Pointer<ChildNodeInstance> ptr in Data.Value->Instances.Instances)
        {
            if (ptr.IsNull) continue;
            ILayoutInstance* instance = ptr.Value->Instance;

            // Kill the chairs (and beds)! Just in case. For some reason you cant sit in them without this anyway- but I remember that being different.
            if (instance->Id.Type == InstanceType.ChairMarker)
            {
                instance->Deinit();
                instance->Dtor(0);
            }
            
            var graphics = (DrawObject*)instance->GetGraphics();
            if (graphics == null) continue;
            graphics->UpdateCulling();
            graphics->UpdateRender();
        }
    }

    private static unsafe void MakeDoorSafe(Pointer<SGActionController> controller)
    {
        if (controller.IsNull) return;
        if (controller.Value->AnimationType != 1) return;
        
        Pointer<SGDoorActionController> door = controller.Cast<SGDoorActionController>();
        door.Value->AnimationType = 0; // 0 perma closed, 2 perma open. This is just to avoid collision
    }

    private unsafe void FixFlags()
    {
        SharedGroupStainInfoEx* stainInfo = (SharedGroupStainInfoEx*)Data.Value->StainInfo;
        stainInfo->SnapFlags |= SnapFlags.NeedsSnap;
        stainInfo->PlacementType = (PlacementType)Furniture.HousingItemCategory;
        
        foreach (Pointer<ChildNodeInstance> ptr in Data.Value->Instances.Instances)
        {
            if (ptr.IsNull) continue;
            ILayoutInstance* instance = ptr.Value->Instance;
            
            if (instance->Id.Type != InstanceType.BgPart) continue;
            
            var bgObject = (BgObjectEx*)((BgPartsLayoutInstance*)instance)->GraphicsObject;
            bgObject->RenderFlags |= BgObjectRenderFlags.Furniture;
        }
    }

    private unsafe void ToggleVariant()
    {
        if (Data.IsNull || Furniture.CustomTalk.RowId == 0) return;

        if (!Variant)
        {
            Data.Value->PlayTimeline(0, 0);
            return;
        }
        
        for (uint i = 1; i < 16; ++i)
        {
            if (!Data.Value->IsTimelineIndexValid(i))
                continue;
            
            Data.Value->PlayTimeline(i, 0);
        }
    }

    public unsafe void SetCollisionMask(MaterialFlag flag, bool enabled = true)
    {
        if (Data.IsNull) return;
        foreach (Pointer<ChildNodeInstance> instance in Data.Value->Instances.Instances)
        {
            if (instance.IsNull) continue;

            if (instance.Value->Instance->GetCollider() == null) continue;

            Pointer<Collider> coll = instance.Value->Instance->GetCollider();

            if (coll.IsNull) continue;
            coll.SetMaterialMask(flag, enabled);
        }
    }

    private unsafe bool TrySetColor()
    { 
        if (!Data.Value->IsPrimaryReady()) return false;
        if (Data.Value->StainInfo == null) return false;
        
        var layout = (LayoutManager*)Data.Value->Layout;

        Stain ??= Data.Value->StainInfo->DefaultStainIndex;

        if (Data.Value->TryApplyStain(Stain.Value))
            return true;
        
        ByteColor* byteColor = SharedGroupLayoutInstance.GetObjectStainColorByIndex(Stain.Value);
        if (byteColor == null) return false;
        
        Data.Value->ApplyStain(byteColor);
        Data.Value->ReapplyStain();
        
        return layout->StainNeedsUpdating != 1;
    }

    private static uint _stainingOwner;
    private bool _stainTaskActive;
    
    private void ApplyStainTask(IFramework framework)
    {
        if (_stainingOwner != 0 && _stainingOwner != Id) return;
        
        if (Data.IsNull)
        {
            StopStainTask();
            return;
        }
        
        _stainingOwner = Id;
        
        Svc.Log.Verbose($"Applying stain {Stain} to {Path}");
        if (TrySetColor())
        {
            Svc.Log.Verbose("Successfully applied stain!");
            LoadMaterial(0, MaterialKey);
            UpdateTransform(); // fixes spinning enigma partitions... LOL
            StopStainTask();
            return;
        }
        
        Svc.Log.Verbose("Failed to apply stain, attempting again..");
    }

    private void StartStainTask()
    {
        if (!_stainTaskActive)
        {
            Svc.Framework.Update += ApplyStainTask;
            _stainTaskActive = true;
        }

        ApplyStainTask(null!);
    }

    private void StopStainTask()
    {
        if (_stainingOwner == Id)
            _stainingOwner = 0;

        if (_stainTaskActive)
        {
            Svc.Framework.Update -= ApplyStainTask;
            _stainTaskActive = false;
        }
    }

    public unsafe void SetTransparency(float transparency)
    {
        foreach (Pointer<ChildNodeInstance> ptr in Data.Value->Instances.Instances)
        {
            if (ptr.Value == null) continue;
            ILayoutInstance* instance = ptr.Value->Instance;
            var graphics = (BgObject*)instance->GetGraphics();
            if (graphics == null) continue;
            graphics->SetTransparency(transparency);
        }
    }
    
    /// <summary>
    /// Load a "material" for this group. This applies to plants, wallpapers, paintings, and fish prints
    /// </summary>
    /// <param name="slot">The child slot to load the material</param>
    /// <param name="key">The model key to load. Found via VaseFlower or GardeningSeed sheets</param>
    public unsafe void LoadMaterial(long slot, ushort key)
    {
        Svc.Log.Verbose($"Attempting to load material {key}");

        if (Data.IsNull) return;

        try
        {
            Memory.SharedGroupLayoutFunctions.TryLoadMaterial(Data, slot, key);
            Svc.Log.Verbose($"Successfully loaded material {key}");
        }
        catch (Exception e)
        {
            Svc.Log.Error($"Failed to load material {key}", e);
        }
    }

    /// <summary>
    /// Load a "sub material" for this group. This generally applies to flowers, as they have different colors to load.
    /// </summary>
    /// <param name="slot">The child slot to load the material</param>
    /// <param name="key">Not entirely sure what this is, but for flowers it is the Unknown1 column in VaseFlower</param>
    /// <param name="subKey">VaseFlower Unknown2, the actual color to load</param>
    public unsafe void LoadSubMaterial(uint slot, ushort key, ushort subKey)
    {
        Svc.Log.Verbose($"Attempting to load sub material {key}");
        if (Data.IsNull) return;
        try
        {
            Memory.SharedGroupLayoutFunctions.TryLoadSubMaterial(Data, slot, key, subKey);
            Svc.Log.Verbose($"Successfully loaded sub material {key}");
        }
        catch (Exception e)
        {
            Svc.Log.Error($"Failed to load sub material {key}", e);
        }
    }

    /// <summary>
    /// Loads aquarium models at specified slots
    /// </summary>
    /// <param name="slot">The slot to load the data into. 0 = Water type (AquariumWater sheet), 1 = Accessory, 2-5 = Fish (AquariumFish sheet)</param>
    /// <param name="key">The model key to load</param>
    /// <param name="size">Typically the size of the aquarium, but for fish it depends on their size.</param>
    public unsafe void LoadAquariumData(uint slot, ushort key, ushort size)
    {
        Svc.Log.Verbose($"Attempting to load aquarium data {key}");
        if (Data.IsNull) return;
        try
        {
            Memory.SharedGroupLayoutFunctions.TryLoadAquariumData(Data, slot, key, size);
            Svc.Log.Verbose($"Successfully loaded aquarium data {key}");
        }
        catch (Exception e)
        {
            Svc.Log.Error($"Failed to load aquarium data {key}", e);
        }
    }

    /// <summary>
    /// Sets the Lightness of supported objects, to my knowledge this is limited to Window objects.
    /// </summary>
    /// <param name="lightness"></param>
    public unsafe void SetLightness(float lightness)
    {
        if (Data.IsNull) return;
        if ((Data.Value->Flags3 & 4) == 0) return;
        
        Memory.SharedGroupLayoutFunctions.SetLightness(Data, (ushort)(lightness == 0f ? 0 : 1), lightness);
        // foreach (Pointer<ChildNodeInstance> child in Data.Value->Instances.Instances)
        // {
        //     if (child.IsNull) continue;
        //     ILayoutInstance* instance = child.Value->Instance;
        //     if (instance->Id.Type != InstanceType.BgPart) continue;
        //     // if ((instance->Flags3 & 8) == 0) continue;
        //     
        //     var bg = (BgObject*)instance->GetGraphics();
        //     ((BgObjectEx*)bg)->Lightness = lightness;
        //     bg->UpdateRender();
        // }
    }

    public unsafe void Dispose()
    {
        ThreadSafety.AssertMainThread();
        Svc.Log.Verbose($"Disposing {Path}");
        
        StopStainTask();

        if (Data.IsNull) return;
        Memory.SharedGroupLayoutFunctions.Destroy(Data);
        Data = null;
    }
}