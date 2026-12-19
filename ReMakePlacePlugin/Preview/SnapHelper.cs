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
            var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
            if (IsTabletopItem(stainInfo) || IsWallItem(stainInfo)) continue;
            
            Memory.SharedGroupLayoutFunctions.FloorSnap(group.Data);
            group.Position = *group.Data.Value->GetTranslationImpl();
            ClearDirtySnap(stainInfo);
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
            var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
            if (!IsWallItem(stainInfo)) continue;
            
            Memory.SharedGroupLayoutFunctions.WallSnap(group.Data);
            group.Position = *group.Data.Value->GetTranslationImpl();
            ClearDirtySnap(stainInfo);
        }
        
        // Enable collision on table surfaces
        foreach (var group in groups)
        {
            if (group.Data.IsNull) continue;
            
            var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
            RecursivelySetCollision(group.Data, IsTableItem(stainInfo));
        }
        
        // Bottom up tabletop pass (yes the game is stupid)
        for (float height = -7.0f; height < 13.5f; height += 0.25f)
        {
            foreach (var group in groups)
            {
                if (group.Data.IsNull) continue;
                
                var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
                if (!IsTableItem(stainInfo) || !IsTabletopItem(stainInfo)) continue;
                
                if (!group.Data.Value->IsColliderActive())
                {
                    if (height <= group.Data.Value->GetTranslationImpl()->Y) continue;
        
                    Memory.SharedGroupLayoutFunctions.FloorSnap(group.Data);
                    group.Data.Value->SetColliderActive(true);
                    group.Position = *group.Data.Value->GetTranslationImpl();
                }
        
                ClearDirtySnap(stainInfo);
            }
        }

        // Second tabletop snapping pass
        foreach (var group in groups)
        {
            if (group.Data.IsNull) continue;
            
            var stainInfo = (SharedGroupStainInfoEx*)group.Data.Value->StainInfo;
            if (stainInfo == null || !stainInfo->SnapFlags.HasFlag(SnapFlags.NeedsSnap)) continue;
            if (!IsTabletopItem(stainInfo)) continue;
            
            Memory.SharedGroupLayoutFunctions.FloorSnap(group.Data);
            group.Position = *group.Data.Value->GetTranslationImpl();
            ClearDirtySnap(stainInfo);
        }

        // Re-disable collision (this all occurs in the same frame, so the player never actually can hit any of the collision)
        foreach (var group in groups)
        {
            if (group.Data.IsNull) continue;
            group.Data.Value->SetColliderActive(false);
        }
    }

    public static void ClearDirtySnap(SharedGroupStainInfoEx* stainInfo)
    {
        if (stainInfo != null && stainInfo->SnapFlags.HasFlag(SnapFlags.NeedsSnap))
            stainInfo->SnapFlags &= ~SnapFlags.NeedsSnap;
    }
    
    public static bool IsTableItem(SharedGroupStainInfoEx* stainInfo) => 
        stainInfo != null && (stainInfo->PlacementType == PlacementType.Table ||
                              stainInfo->Flags.HasFlag(SharedGroupStainFlagsEx.TableSurface));

    public static bool IsWallItem(SharedGroupStainInfoEx* stainInfo) =>
        stainInfo != null && (stainInfo->PlacementType == PlacementType.Wall ||
                              stainInfo->Flags.HasFlag(SharedGroupStainFlagsEx.WallMount));
    
    public static bool IsTabletopItem(SharedGroupStainInfoEx* stainInfo) => 
        stainInfo != null && (stainInfo->PlacementType == PlacementType.Tabletop ||
                              stainInfo->Flags.HasFlag(SharedGroupStainFlagsEx.Tabletop));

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