using System;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.Graphics.Render;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Group;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Layer;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Node;
using FFXIVClientStructs.Interop;
using FFXIVClientStructs.STD;

namespace ReMakePlacePlugin.Preview;

/// <summary>
/// Helper struct to hold data on real furniture when we go to re-enable them.
/// This is to fix certain models having the wrong models enabled after previewing.
/// </summary>
public struct FurnitureState
{
    public HousingObjectId Id;
    public InstanceState[] InstanceStates;

    public static unsafe FurnitureState CopyAndDisable(Pointer<HousingObject> obj)
    {
        if (obj.IsNull) throw new NullReferenceException("Provided HousingObject is null");

        FurnitureState temp = new()
        {
            Id = obj.Value->HousingObjectId
        };

        SharedGroupLayoutInstance* group = obj.Value->SharedGroupLayoutInstance;
        
        if (group is null)
            return temp;

        ref StdVector<Pointer<ChildNodeInstance>> instances = ref group->Instances.Instances;
        temp.InstanceStates = new InstanceState[instances.Count];

        for (int i = 0; i < instances.Count; i++)
        {
            Pointer<ChildNodeInstance> ptr = instances[i];
            if (ptr.IsNull) continue;

            ILayoutInstance* instance = ptr.Value->Instance;
            var type = instance->Id.Type;
            uint extra = 0;
            float intensity = 0;

            if (type == InstanceType.BgPart)
            {
                var graphics = (BgObjectEx*)((BgPartsLayoutInstance*)instance)->GraphicsObject;
                if (graphics is not null)
                {
                    extra = graphics->RenderType;
                    graphics->RenderType = 0; 
                }
            }

            if (type == InstanceType.Light)
            {
                var graphics = ((LightLayoutInstance*)instance)->GraphicsObject;
                if (graphics is not null)
                {
                    var light = graphics->RenderLight;
                    if (light is not null)
                    {
                        extra = (uint)light->LightFlags;
                        light->LightFlags &= ~LightFlags.TimeAdjusted;

                        intensity = light->Intensity;
                        light->Intensity = 0;
                    }
                    
                    graphics->IsVisible = false;
                    graphics->UpdateRender();
                }

                instance->Flags3 &= unchecked((byte)~4);
            }
            
            InstanceState instanceState = new(instance->IsActive, type, extra, intensity);
            temp.InstanceStates[i] = instanceState;
        }

        group->SetActive(false);
        group->SetColliderActive(true);

        return temp;
    }

    public unsafe void ApplyStateTo(Pointer<HousingObject> obj)
    {
        if (obj.IsNull) throw new NullReferenceException("Provided HousingObject is null");
        
        SharedGroupLayoutInstance* group = obj.Value->SharedGroupLayoutInstance;
        if (group is null) return;

        if (obj.Value->HousingObjectId != Id)
        {
            group->SetActive(true);
            return;
        }

        ref StdVector<Pointer<ChildNodeInstance>> instances = ref group->Instances.Instances;
        for (int i = 0; i < instances.Count; i++)
        {
            Pointer<ChildNodeInstance> ptr = instances[i];
            if (ptr.IsNull) continue;

            var state = InstanceStates[i];
            
            ILayoutInstance* instance = ptr.Value->Instance;
            instance->SetActive(state.Enabled);

            var type = instance->Id.Type;
            if (type != state.InstanceType) continue;
            
            if (type == InstanceType.BgPart)
            {
                var graphics = (BgObjectEx*)((BgPartsLayoutInstance*)instance)->GraphicsObject;
                if (graphics is not null)
                {
                    graphics->RenderType = state.Extra; 
                }
            }
            
            if (type == InstanceType.Light)
            {
                var graphics = ((LightLayoutInstance*)instance)->GraphicsObject;
                if (graphics is not null)
                {
                    var light = graphics->RenderLight;
                    if (light is not null)
                    {
                        light->LightFlags = (LightFlags)state.Extra;
                        light->Intensity = state.Intensity;
                    }

                    graphics->IsVisible = true;
                    graphics->UpdateRender();
                }

                instance->Flags3 &= 4;
            }
        }
    }
}

public readonly struct InstanceState(bool enabled, InstanceType instanceType, uint extra, float intensity)
{
    public readonly bool Enabled = enabled;
    public readonly InstanceType InstanceType = instanceType;
    public readonly uint Extra = extra;
    public readonly float Intensity = intensity;
}