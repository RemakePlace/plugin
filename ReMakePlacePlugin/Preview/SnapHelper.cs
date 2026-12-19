using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Group;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Node;
using FFXIVClientStructs.Interop;

namespace ReMakePlacePlugin.Preview;

public static unsafe class SnapHelper
{
    public static void Snap(List<SharedGroup> groups)
    {
        // Disable all collision
        foreach (var group in groups)
        {
            if (group.Data.IsNull) continue;
            group.Data.Value->SetColliderActive(false);
        }
        
        // Apply floor snapping
        foreach (var group in groups)
        {
            if (group.Data.IsNull) continue;
            if (TryApplyFloorSnapping(group.Data))
            {
                group.Position = *group.Data.Value->GetTranslationImpl();
                
                var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
                if (stainInfo is not null)
                    stainInfo->SnapFlags &= ~SnapFlags.NeedsSnap;
            }
        }
        
        // Enable collision on wall surfaces
        foreach (var group in groups)
        {
            if (group.Data.IsNull) continue;
            var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
            bool active = stainInfo is not null && stainInfo->Flags.HasFlag(SharedGroupStainFlagsEx.WallSurface);
            group.Data.Value->SetColliderActive(active);
        }
        
        // Apply wall snapping
        foreach (var group in groups)
        {
            if (group.Data.IsNull) continue;
            if (TryApplyWallSnapping(group.Data))
            {
                group.Position = *group.Data.Value->GetTranslationImpl();
                
                var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
                stainInfo->SnapFlags &= ~SnapFlags.NeedsSnap;
            }
        }
        
        // Enable collision on table surfaces
        foreach (var group in groups)
        {
            if (group.Data.IsNull) continue;
            
            var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
            
            bool active = stainInfo is not null &&
                          (stainInfo->PlacementType == PlacementType.Table ||
                           stainInfo->Flags.HasFlag(SharedGroupStainFlagsEx.TableSurface));

            RecursivelySetCollision(group.Data, active);
        }
        
        // Bottom up tabletop pass (yes the game is stupid)
        for (float height = -7.0f; height < 13.5f; height += 0.25f)
        {
            foreach (var group in groups)
            {
                if (group.Data.IsNull) continue;
                
                var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
                if (stainInfo is null) continue;
                
                bool isTableTop = stainInfo->PlacementType == PlacementType.Tabletop || stainInfo->Flags.HasFlag(SharedGroupStainFlagsEx.Tabletop);
                bool isTableSurface = stainInfo->PlacementType == PlacementType.Table || stainInfo->Flags.HasFlag(SharedGroupStainFlagsEx.TableSurface);
        
                if (!isTableTop || !isTableSurface) continue;
                if (!group.Data.Value->IsColliderActive())
                {
                    if (height <= group.Data.Value->GetTranslationImpl()->Y) continue;
        
                    Memory.SharedGroupLayoutFunctions.FloorSnap(group.Data);
                    group.Data.Value->SetColliderActive(true);
                    group.Position = *group.Data.Value->GetTranslationImpl();
                }
        
                stainInfo->SnapFlags &= ~SnapFlags.NeedsSnap;
            }
        }

        // Second tabletop snapping pass
        foreach (var group in groups)
        {
            if (group.Data.IsNull) continue;
            
            var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
            if (stainInfo is null) continue;
            if (!stainInfo->SnapFlags.HasFlag(SnapFlags.NeedsSnap)) continue;

            if (stainInfo->PlacementType == PlacementType.Tabletop || stainInfo->Flags.HasFlag(SharedGroupStainFlagsEx.Tabletop))
            {
                Memory.SharedGroupLayoutFunctions.FloorSnap(group.Data);
                group.Position = *group.Data.Value->GetTranslationImpl();
                stainInfo->SnapFlags &= ~SnapFlags.NeedsSnap;
            }
        }

        // Re-disable collision (this all occurs in the same frame, so the player never actually can hit any of the collision)
        foreach (var group in groups)
        {
            if (group.Data.IsNull) continue;
            group.Data.Value->SetColliderActive(false);
        }
    }

    private static bool TryApplyFloorSnapping(SharedGroupLayoutInstance* group)
    {
        var stainInfo = (SharedGroupStainInfoEx*)group->StainInfo;
        if (stainInfo is null)
        {
            Memory.SharedGroupLayoutFunctions.FloorSnap(group);
            return true;
        }
        
        var type = stainInfo->PlacementType;
        var flags = stainInfo->Flags;

        if (type != PlacementType.Tabletop && type != PlacementType.Wall && !flags.HasFlag(SharedGroupStainFlagsEx.Tabletop) && !flags.HasFlag(SharedGroupStainFlagsEx.WallMount))
        {
            Memory.SharedGroupLayoutFunctions.FloorSnap(group);
            return true;
        }

        return false;
    }

    private static bool TryApplyWallSnapping(SharedGroupLayoutInstance* group)
    {
        var stainInfo = (SharedGroupStainInfoEx*)group->StainInfo;
        if (stainInfo is null) return false;
        
        var type = stainInfo->PlacementType;
        var flags = stainInfo->Flags;

        if (type == PlacementType.Wall || flags.HasFlag(SharedGroupStainFlagsEx.WallMount))
        {
            Memory.SharedGroupLayoutFunctions.WallSnap(group);
            return true;
        }

        return false;
    }

    private static void RecursivelySetCollision(SharedGroupLayoutInstance* group, bool enabled)
    {
        byte flags2 = (byte)group->PrefabFlags2;
        flags2 = (byte)((flags2 & ~0x08) | (enabled ? 0x08 : 0));
        *(byte*)&group->PrefabFlags2 = flags2;
        
        foreach (Pointer<ChildNodeInstance> child in group->Instances.Instances)
        {
            if (child.IsNull) continue;
            ILayoutInstance* instance = child.Value->Instance;

            if (instance->Id.Type == InstanceType.SharedGroup)
            {
                RecursivelySetCollision((SharedGroupLayoutInstance*)instance, enabled);
            }
            else if (instance->Id.Type != InstanceType.CollisionBox)
            {
                instance->SetColliderActive(enabled);
            }
        }
    }
}