using System;
using System.Collections.Generic;
using ECommons.DalamudServices;
using Lumina.Excel.Sheets;
using CSLayoutWorld = FFXIVClientStructs.FFXIV.Client.LayoutEngine.LayoutWorld;

namespace ReMakePlacePlugin.Preview;

/// <summary>
/// Currently only works for interior fixtures, we'll need a safe way to preview exterior without collisions.
/// </summary>
public class FixturePreviewManager(PreviewManager previewManager) : IDisposable
{
    private readonly Dictionary<uint, CommonFixture[]> _interiorFixtureCache = [];
    private bool _isPreviewingFixtures;

    private void CopyCurrentFixtures()
    {
        if (_isPreviewingFixtures) return;
        _interiorFixtureCache.Clear();
        
        for (int i = 0; i < IndoorAreaData.FloorMax; i++)
        {
            CommonFixture[] fixtures = Memory.Instance.GetInteriorCommonFixtures(i);
            if (fixtures.Length == 0) continue;
            _interiorFixtureCache.Add((uint)i, fixtures);
        }
    }

    public unsafe void PlaceOldFixtures()
    {
        _isPreviewingFixtures = false;
        
        if (!previewManager.IsPreviewing || !Memory.Instance.HousingModule->IsIndoors())
        {
            _interiorFixtureCache.Clear();
            return;
        }
        
        foreach ((uint floor, CommonFixture[] fixtures) in _interiorFixtureCache)
        {
            foreach (var fixture in fixtures)
            {
                CSLayoutWorld.SetInteriorFixture(floor, (uint)fixture.FixtureType, 0, fixture.FixtureKey, (sbyte)(fixture.Stain?.RowId ?? 0));
            }
        }
    }

    public void Clear()
    {
        _isPreviewingFixtures = false;
        _interiorFixtureCache.Clear();
    }

    public void PreviewFixtures(List<Fixture> fixtures)
    {
        if (!_isPreviewingFixtures)
        {
            CopyCurrentFixtures();
        }
        
        foreach (var fixture in fixtures)
        {
            if (!_floorMap.TryGetValue(fixture.level, out uint floor)) continue;
            if (!_partMap.TryGetValue(fixture.type, out uint part)) continue;
            if (!TryGetFixtureFromItem(fixture.itemId, out int id)) continue;
            CSLayoutWorld.SetInteriorFixture(floor, part, 0, id);
        }
        
        _isPreviewingFixtures = true;
    }

    private readonly Dictionary<string, uint> _floorMap = new()
    {
        { "Ground Floor", 0 },
        { "Upper Floor", 1 },
        { "Basement", 2 },
        { "Main", 3 }
    };

    private readonly Dictionary<string, uint> _partMap = new()
    {
        { "Wall", 0 },
        { "Window", 1 },
        { "Door", 2 },
        { "Floor", 3 },
        { "Light", 4 }
    };

    private bool TryGetFixtureFromItem(uint itemId, out int id)
    {
        id = 0;
        if (!Svc.Data.GetExcelSheet<Item>().TryGetRow(itemId, out var row)) return false;
        if (row.AdditionalData.Is<HousingInterior>())
        {
            id = (int)row.AdditionalData.RowId;
            return true;
        }

        if (row.AdditionalData.Is<HousingExterior>())
        {
            id = (int)row.AdditionalData.RowId;
            return true;
        }

        return false;
    }
    
    public void Dispose()
    {
        Svc.Framework.Run(() =>
        {
            PlaceOldFixtures();
            Clear();
        });
    }
}