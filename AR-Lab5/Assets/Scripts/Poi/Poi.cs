using System;
using System.Collections.Generic;

// Метка (POI): точка с координатами, радиусом и контентом, который в ней появляется.
[Serializable]
public class Poi
{
    public string id;
    public string name;
    public double lat;
    public double lon;
    public float radius;
    public string contentId;
    public string color;
}

// Обёртка для JsonUtility: сериализует список меток в файл
[Serializable]
public class PoiList
{
    public List<Poi> items = new List<Poi>();
}

// Пара «метка + расстояние до неё» для списка ближайших
public readonly struct PoiDistance
{
    public readonly Poi poi;
    public readonly double distance;

    // Пара «метка + расстояние» для списка ближайших
    public PoiDistance(Poi poi, double distance)
    {
        this.poi = poi;
        this.distance = distance;
    }
}
