using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using Dalamud.Game.ClientState;
using ECommons;
using ECommons.DalamudServices;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.LayoutEngine.Group;
using FFXIVClientStructs.Interop;
using Lumina.Excel.Sheets;
using ReMakePlacePlugin.Objects;
using ReMakePlacePlugin.Util;
using HousingFurniture = FFXIVClientStructs.FFXIV.Client.Game.HousingFurniture;

namespace ReMakePlacePlugin.Preview;

public class PreviewManager : IDisposable
{
    public readonly Dictionary<uint, SharedGroup> Furniture = [];
    public bool IsPreviewing { get; private set; }
    
    private CancellationTokenSource _cts = new();
    private ReMakePlacePlugin Plugin { get; }
    
    private FileSystemWatcher SaveWatcher { get; }
    private FixturePreviewManager FixturePreviewManager { get; }

    public PreviewManager(ReMakePlacePlugin plugin)
    {
        Svc.ClientState.ZoneInit += OnZoneInit;
        Plugin = plugin;

        SaveWatcher = new FileSystemWatcher();
        SaveWatcher.NotifyFilter = NotifyFilters.LastWrite;
        SaveWatcher.Changed += OnFileSaved;

        FixturePreviewManager = new FixturePreviewManager(this);
    }

    private readonly Lock _hotReloadLock = new();

    private void OnFileSaved(object sender, FileSystemEventArgs e)
    {
        if (!IsPreviewing) return;
        
        Svc.Framework.Run(() =>
        {
            if (!_hotReloadLock.TryEnter()) return;
            
            Clear();
            PreviewLayout(true);
        });
    }

    private void OnZoneInit(ZoneInitEventArgs obj)
    {
        IsPreviewing = false;
        _cachedFurnitureStates.Clear();
        _furnitureShowing = true;
        FixturePreviewManager.Clear();
        Clear();
    }
    
    private readonly Dictionary<int, FurnitureState> _cachedFurnitureStates = new();

    private bool _furnitureShowing = true;

    // store start/end for preview plot so preview can be ended from anywhere
    private int _previewYardStart;
    private int _previewYardEnd;

    // store the plot location so hot reloads keep previewing on the original plot
    private Location _previewPlotLocation;

    /// <summary>
    /// Toggles the current furniture's visibility while retaining player interaction.
    /// </summary>
    /// <param name="enabled">Whether the furniture should be visible</param>
    public unsafe void ToggleRealFurniture(bool enabled)
    {
        HousingManager* man = HousingManager.Instance();
        if (man is null) return;

        GameObjectManager* gameObjectManager = GameObjectManager.Instance();
        if (gameObjectManager is null) return;

        // Outdoors furniture
        if (Memory.Instance.GetCurrentTerritory() == Memory.HousingArea.Outdoors)
        {
            ToggleRealOutdoorFurniture(man, gameObjectManager, enabled);
            _furnitureShowing = enabled;
            return;
        }

        HousingFurnitureManager* furnMan = man->GetFurnitureManager();
        if (furnMan is null) return;

        // Toggle event npcs
        foreach (Pointer<GameObject> obj in gameObjectManager->Objects.IndexSorted)
        {
            if (obj.IsNull) continue;
            if (obj.Value->GetObjectKind() != ObjectKind.EventNpc) continue;
            obj.Value->SetVisibility((byte)(enabled ? 0 : 1));
        }
        
        ref var arr = ref furnMan->ObjectManager.ObjectArray;
        int max = Math.Min(arr.Objects.Length, arr.ObjectCount);
        foreach (Pointer<HousingFurniture> ptr in furnMan->FurnitureVector)
        {
            if (ptr.IsNull) continue;
            
            int index = ptr.Value->Index;
            if ((uint)index >= (uint)max) continue;
            
            var obj = (HousingObject*)arr.Objects[index].Value;
            if (obj == null) continue;

            ToggleHousingObject(index, obj, enabled);
        }
        
        // Clear the cached furniture after stopping preview
        if (enabled) _cachedFurnitureStates.Clear();
        _furnitureShowing = enabled;
    }

    private unsafe void SavePreviewPlot()
    {
        Plugin.GetPlotLocation(); // update current plot
        _previewPlotLocation = ReMakePlacePlugin.PlotLocation;

        byte plot = Memory.Instance.HousingModule->outdoorTerritory->Plot;

        // A plot's yard indexs run up to where the next plot starts, also works for plots 30/60
        _previewYardStart = ReMakePlacePlugin.GetYardIndex(plot, 0);
        _previewYardEnd = ReMakePlacePlugin.GetYardIndex((byte)(plot + 1), 0);
    }

    // The cache for outdoors is saved by yard index, rather than object index
    private unsafe void ToggleRealOutdoorFurniture(HousingManager* man, GameObjectManager* gameObjectManager, bool enabled)
    {
        HousingFurnitureManager* furnMan = man->GetFurnitureManager();
        if (furnMan is null) return;

        var itemPositions = new List<Vector3>();

        // Toggle normal yard furniture
        ref var arr = ref furnMan->ObjectManager.ObjectArray;
        Span<HousingFurniture> furnitureMemory = furnMan->FurnitureMemory;
        for (int yardIndex = _previewYardStart; yardIndex < _previewYardEnd; yardIndex++)
        {
            int index = furnitureMemory[yardIndex].Index;
            if ((uint)index >= (uint)arr.Objects.Length) continue; // comes back as -1 for empty slots, mailboxes, stables, etc

            var obj = (HousingObject*)arr.Objects[index].Value;
            if (obj == null) continue;
            if (obj->HousingFurnitureIndex != yardIndex) continue;

            itemPositions.Add(obj->Position);
            ToggleHousingObject(yardIndex, obj, enabled);
        }

        // Toggle mailboxes, stables, etc
        foreach (Pointer<GameObject> ptr in gameObjectManager->Objects.IndexSorted)
        {
            if (ptr.IsNull) continue;
            if (ptr.Value->GetObjectKind() != ObjectKind.HousingEventObject) continue;

            var obj = (HousingObject*)ptr.Value;
            if (obj->HousingFurnitureIndex < _previewYardStart || obj->HousingFurnitureIndex >= _previewYardEnd) continue;

            itemPositions.Add(obj->Position);
            ToggleHousingObject(obj->HousingFurnitureIndex, obj, enabled);
        }

        // Toggle event npcs standing on their parent item because charactermanager is optional :)
        foreach (Pointer<GameObject> obj in gameObjectManager->Objects.IndexSorted)
        {
            if (obj.IsNull) continue;
            if (obj.Value->GetObjectKind() != ObjectKind.EventNpc) continue;

            Vector3 npcPosition = obj.Value->Position;
            //constant is to cope with two chocos being stabled side-by-side instead of centered
            if (!itemPositions.Any(p => Vector2.Distance(new(p.X, p.Z), new(npcPosition.X, npcPosition.Z)) <= 1.2f)) continue;

            obj.Value->SetVisibility((byte)(enabled ? 0 : 1));
        }

        // Clear the cached furniture after stopping preview
        if (enabled) _cachedFurnitureStates.Clear();
    }

    private unsafe void ToggleHousingObject(int key, HousingObject* obj, bool enabled)
    {
        SharedGroupLayoutInstance* group = obj->SharedGroupLayoutInstance;
        if (group == null) return;

        switch (enabled)
        {
            case true:
                if (!_cachedFurnitureStates.TryGetValue(key, out var state))
                {
                    group->SetActive(true);
                    break;
                }

                state.ApplyStateTo(obj);
                break;
            case false:
                _cachedFurnitureStates.TryAdd(key, FurnitureState.CopyAndDisable(obj));
                break;
        }
    }
    
    /// <summary>
    /// Preview all the items in the current housing layout.
    /// </summary>
    public void PreviewLayout(bool ignoreCurrentFurniture = false)
    {
        SaveLayoutManager.ImportLayout(Plugin.Config.SaveLocation);

        SaveWatcher.EnableRaisingEvents = false;
        SaveWatcher.Path = Path.GetDirectoryName(Plugin.Config.SaveLocation) ?? throw new InvalidOperationException();
        SaveWatcher.Filter = Path.GetFileName(Plugin.Config.SaveLocation);
        SaveWatcher.EnableRaisingEvents = true;

        // Allow hotreload to continue working even after leaving the plot
        if (!ignoreCurrentFurniture && !CheckModeForPreview()) return;

        if (Memory.Instance.GetCurrentTerritory() == Memory.HousingArea.Indoors)
        {
            var queue = new Queue<HousingItem>(Plugin.InteriorItemList);
            if (!ignoreCurrentFurniture) ToggleRealFurniture(false);
            Svc.Framework.RunOnTick(() => PreviewInteriorItems(queue), cancellationToken: _cts.Token);
            FixturePreviewManager.PreviewFixtures(Plugin.Layout.interiorFixture);
        }
        else if (Memory.Instance.GetCurrentTerritory() == Memory.HousingArea.Outdoors)
        {
            if (!ignoreCurrentFurniture) SavePreviewPlot(); // save the plot when preview starts - hotreload passes true, so plot won't be re-checked

            var queue = new Queue<HousingItem>(Plugin.ExteriorItemList);
            if (!ignoreCurrentFurniture) ToggleRealFurniture(false);
            Svc.Framework.RunOnTick(() => PreviewExteriorItems(queue), cancellationToken: _cts.Token);
        }

        IsPreviewing = true;
    }

    /// <summary>
    /// Spawns the furniture for the given path.
    /// </summary>
    /// <param name="furniture">The row reference for the furniture</param>
    /// <param name="position">Position to spawn furniture</param>
    /// <param name="rotation">Rotation of the furniture</param>
    /// <param name="stain">RowId for the stain to use</param>
    /// <param name="materialItem">The Item rowId for the material used (Wallpaper, paintings, etc.)</param>
    /// <param name="variant">Whether this item has been toggled to a different state (plays timeline index 1)</param>
    public void PreviewItem(FurnitureRef furniture, Vector3 position, float rotation, byte stain, uint materialItem, bool variant)
    {
        if (materialItem != 0)
        {
            ushort materialKey = GetMaterialKey(materialItem);
            if (materialKey != 0)
            {
                Add(new SharedGroup(furniture, _cts.Token)
                {
                    MaterialKey = materialKey,
                    Position = position,
                    Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation),
                    Variant = variant
                });

                return;
            }
        }

        Add(new SharedGroup(furniture, _cts.Token)
        {
            Stain = stain,
            Position = position,
            Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, rotation),
            Variant = variant
        });
    }

    private static ushort GetMaterialKey(uint materialItem)
    {
        return Svc.Data.GetExcelSheet<VaseFlower>().FirstOr0(p => p.Item.RowId == materialItem).Unknown0;
    }

    /// <summary>
    /// Preview a queue of interior housing items
    /// </summary>
    /// <param name="queue"></param>
    public void PreviewInteriorItems(Queue<HousingItem> queue)
    {
        if (queue.Count == 0) return;
        while (queue.TryDequeue(out var item))
        {
            if (HousingData.Instance.TryGetFurnitureByItemId(item.ItemKey, out var furniture))
            {
                PreviewItem(new FurnitureRef(furniture), item.GetLocation(), item.Rotate, item.Stain, item.MaterialItemKey, item.IsConsumed);
            }
            else
            {
                Svc.Log.Error($"Cannot identify item: {item.Name}");
            }
        }
        
        // TODO: Make an event for all furniture being loaded, THEN run this function when that is raised
        Svc.Framework.RunOnTick(() => SnapHelper.Snap(Furniture.Values.ToList()), TimeSpan.FromSeconds(2),  cancellationToken: _cts.Token);
        Svc.Framework.RunOnTick(() => SnapHelper.Snap(Furniture.Values.ToList()), TimeSpan.FromSeconds(4),  cancellationToken: _cts.Token);
        Svc.Framework.RunOnTick(() => SnapHelper.Snap(Furniture.Values.ToList()), TimeSpan.FromSeconds(6),  cancellationToken: _cts.Token);
        Svc.Framework.RunOnTick(() => SnapHelper.Snap(Furniture.Values.ToList()), TimeSpan.FromSeconds(8),  cancellationToken: _cts.Token);
    }
    
    /// <summary>
    /// Preview a queue of exterior items. This rotates the items for the plot the player is in.
    /// </summary>
    /// <param name="queue"></param>
    public void PreviewExteriorItems(Queue<HousingItem> queue)
    {
        if (queue.Count == 0) return;
        while (queue.TryDequeue(out var item))
        {
            if (HousingData.Instance.TryGetYardObjectByItemId(item.ItemKey, out var furniture))
            {
                var rotateVector = Quaternion.CreateFromAxisAngle(Vector3.UnitY, -_previewPlotLocation.rotation);
                var position = Vector3.Transform(item.GetLocation(), rotateVector) + _previewPlotLocation.ToVector();
                float rotation = item.Rotate - _previewPlotLocation.rotation;
                
                PreviewItem(new FurnitureRef(furniture), position, rotation, item.Stain, item.MaterialItemKey, item.IsConsumed);
            }
            else
            {
                Svc.Log.Error($"Cannot identify item: {item.Name}");
            }
        }
    }
    
    public static unsafe bool CheckModeForPreview()
    {
        HousingModule* module = Memory.Instance.HousingModule;
        if (module->IsIndoors())
            return true;

        // Returns false if not in a plot, true if in a plot.
        return module->IsOutdoors() && (byte)(module->currentTerritory->Plot + 1) != 0;
    }

    public SharedGroup this[uint id] => Furniture[id];

    public void Add(SharedGroup sharedGroup) => Add(sharedGroup.Id, sharedGroup);
    public void Add(uint id, SharedGroup sharedGroup)
    {
        Furniture.Add(id, sharedGroup);
        sharedGroup.Spawn();
    }
    
    public bool Remove(SharedGroup sharedGroup) => Remove(sharedGroup.Id, out _);
    public bool Remove(uint id, out SharedGroup? sharedGroup) => Furniture.Remove(id, out sharedGroup);

    public void Clear(bool disposing = false)
    {
        _cts.Cancel();
        _cts.Dispose();
        
        foreach (var furn in Furniture.Values)
        {
            try
            {
                furn.Dispose();
            }
            catch (Exception e)
            {
                Svc.Log.Error(e, "Error while disposing Shared Group");
            }
        } 
        
        Furniture.Clear();
        
        FixturePreviewManager.PlaceOldFixtures();
        IsPreviewing = false;
        
        if (!disposing) _cts = new CancellationTokenSource();
    }

    public void Dispose()
    {
        Svc.ClientState.ZoneInit -= OnZoneInit;
        SaveWatcher.Changed -= OnFileSaved;
        
        SaveWatcher.Dispose();
        FixturePreviewManager.Dispose();

        Svc.Framework.Run(() =>
        {
            if (!_furnitureShowing)
                ToggleRealFurniture(true);
            
            Clear(true);
        });
    }
}