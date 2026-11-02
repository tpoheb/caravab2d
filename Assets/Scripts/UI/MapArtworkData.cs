using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Разметка рисунка: координаты от левого верхнего угла, независимо от размера UI.</summary>
[CreateAssetMenu(fileName = "WorldMapArtwork", menuName = "1000 дорог/Разметка карты")]
public sealed class MapArtworkData : ScriptableObject
{
    [Serializable] public sealed class CityPoint
    {
        public CityData city;
        public Vector2 position;
        public Vector2 hitSize = new Vector2(.05f, .065f);
    }

    [Serializable] public sealed class Road
    {
        public CityData from;
        public CityData to;
        public Vector2[] points;
    }

    public Sprite background;
    public Sprite panelSprite;
    public Sprite markerSprite;
    public Vector2 artworkSize = new Vector2(1792, 876);
    public CityPoint[] cities = Array.Empty<CityPoint>();
    public Road[] roads = Array.Empty<Road>();

    public CityPoint FindCity(CityData city)
    {
        foreach (var point in cities)
            if (point.city == city) return point;
        return null;
    }

    public Vector2 RoadPosition(CityData from, CityData to, float progress)
    {
        foreach (var road in roads)
        {
            if (road.from == from && road.to == to) return Sample(road.points, progress);
            if (road.from == to && road.to == from) return Sample(road.points, 1f - progress);
        }
        // Резерв для новых маршрутов до обновления иллюстрации.
        return Vector2.Lerp(FindCity(from)?.position ?? Vector2.zero,
            FindCity(to)?.position ?? Vector2.zero, Mathf.Clamp01(progress));
    }

    public static Vector2 Sample(IReadOnlyList<Vector2> points, float progress)
    {
        if (points == null || points.Count == 0) return Vector2.zero;
        float total = 0;
        for (int i = 1; i < points.Count; i++) total += Vector2.Distance(points[i - 1], points[i]);
        float remaining = Mathf.Clamp01(progress) * total;
        for (int i = 1; i < points.Count; i++)
        {
            float length = Vector2.Distance(points[i - 1], points[i]);
            if (length > 0 && remaining <= length)
                return Vector2.Lerp(points[i - 1], points[i], remaining / length);
            remaining -= length;
        }
        return points[points.Count - 1];
    }

    public static Vector2 ToLocal(Vector2 point, Vector2 size)
        => new Vector2((point.x - .5f) * size.x, (.5f - point.y) * size.y);

    public static string DisplayName(City city)
    {
        string value = city != null ? city.CityName : "";
        int start = 0;
        while (start < value.Length && (char.IsDigit(value[start]) || char.IsWhiteSpace(value[start]))) start++;
        return value.Substring(start);
    }
}
