using System;
using Lumina.Excel;
using Lumina.Excel.Sheets;

namespace ReMakePlacePlugin.Preview;

public enum FurnitureType
{
    Indoor,
    Outdoor
}

public class FurnitureRef
{
    private RowRef<HousingFurniture> _furniture;
    private RowRef<HousingYardObject> _yardObject;
    public FurnitureType FurnitureType { get; init; }

    public FurnitureRef(RowRef<HousingFurniture> furniture)
    {
        _furniture = furniture;
        FurnitureType = FurnitureType.Indoor;
    }

    public FurnitureRef(RowRef<HousingYardObject> yardObject)
    {
        _yardObject = yardObject;
        FurnitureType = FurnitureType.Outdoor;
    }

    public ushort ModelKey
    {
        get
        {
            return FurnitureType switch
            {
                FurnitureType.Indoor => _furniture.Value.ModelKey,
                FurnitureType.Outdoor => _yardObject.Value.ModelKey,
                _ => throw new ArgumentOutOfRangeException()
            };
        }
    }

    public string Path
    {
        get
        {
            ushort model = ModelKey;
            return FurnitureType switch
            {
                FurnitureType.Indoor => $"bgcommon/hou/indoor/general/{model:0000}/asset/fun_b0_m{model:0000}.sgb",
                FurnitureType.Outdoor => $"bgcommon/hou/outdoor/general/{model:0000}/asset/gar_b0_m{model:0000}.sgb",
                _ => throw new ArgumentOutOfRangeException()
            };
        }
    }

    public RowRef<CustomTalk> CustomTalk
    {
        get
        {
            return FurnitureType switch
            {
                FurnitureType.Indoor => _furniture.Value.CustomTalk,
                FurnitureType.Outdoor => _yardObject.Value.CustomTalk,
                _ => throw new ArgumentOutOfRangeException()
            };
        }
    }
}