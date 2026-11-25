using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Оформление миникарты: рисунок мира, значок города и привязка рисунка к настольной доске.
/// Положения городов и клеток берутся из сцены через <see cref="worldArea"/>; здесь хранятся
/// только поправки значков городов (<see cref="cityOffsets"/>), которые меняют миникарту, но не доску.
/// </summary>
[CreateAssetMenu(fileName = "WorldMapArtwork", menuName = "1000 дорог/Разметка карты")]
public sealed class MapArtworkData : ScriptableObject
{
    /// <summary>Сдвиг значка одного города на рисунке миникарты.</summary>
    [Serializable]
    public sealed class CityOffset
    {
        // Первое строковое поле Unity показывает заголовком элемента списка; заполняется само.
        [HideInInspector] public string name;
        [Tooltip("Ассет CityData города (Assets/Data/Cities).")]
        public CityData city;
        [Tooltip("Сдвиг значка в пикселях рисунка миникарты: x — вправо, y — вверх.")]
        public Vector2 offset;
    }

    [Tooltip("Рисунок миникарты. Он растягивается ровно на область worldArea.")]
    public Sprite background;
    [Tooltip("Значок города на миникарте.")]
    public Sprite citySprite;
    [Tooltip("Спрайт кнопки закрытия окна карты.")]
    public Sprite closeSprite;
    [Tooltip("Область доски в мировых координатах XZ, которую покрывает рисунок: x, z — левый нижний угол.")]
    public Rect worldArea;
    [Tooltip("Поправки положения значков только на миникарте. Доска, клетки и движение не меняются. " +
        "Работают, когда назначены рисунок и worldArea.")]
    public List<CityOffset> cityOffsets = new();

    public bool HasWorldArea => worldArea.width > 0 && worldArea.height > 0;

    /// <summary>Отношение сторон рисунка; без рисунка — отношение сторон области доски.</summary>
    public float Aspect => background != null && background.rect.height > 0
        ? background.rect.width / background.rect.height
        : HasWorldArea ? worldArea.width / worldArea.height : 16f / 9f;

    /// <summary>Сдвиг значка города в пикселях рисунка; без записи — ноль.</summary>
    public Vector2 PictureOffset(CityData city)
    {
        if (city == null || cityOffsets == null) return Vector2.zero;
        foreach (var entry in cityOffsets)
            if (entry != null && entry.city == city) return entry.offset;
        return Vector2.zero;
    }

    /// <summary>
    /// Записывает сдвиг значка города в пикселях рисунка: меняет строку города или добавляет недостающую.
    /// Открытая миникарта в Editor перестраивается сразу.
    /// </summary>
    public void SetPictureOffset(CityData city, Vector2 offset)
    {
        if (city == null) return;
        cityOffsets ??= new List<CityOffset>();
        var entry = cityOffsets.Find(item => item != null && item.city == city);
        if (entry == null) cityOffsets.Add(entry = new CityOffset { city = city });
        entry.name = DisplayName(city.cityName);
        entry.offset = offset;
#if UNITY_EDITOR
        Revision++;
#endif
    }

    /// <summary>
    /// Ненулевые поправки городов в мировых единицах доски (плоскость XZ) для <see cref="MapTopology.Build"/>.
    /// Пиксели переводятся через размер рисунка и worldArea, на которую он растянут.
    /// </summary>
    public Dictionary<City, Vector3> BoardOffsets(IEnumerable<City> cities)
    {
        var result = new Dictionary<City, Vector3>();
        if (cities == null || background == null || !HasWorldArea) return result;
        Vector2 picture = background.rect.size;
        if (picture.x <= 0 || picture.y <= 0) return result;
        foreach (var city in cities)
        {
            if (city == null || result.ContainsKey(city)) continue;
            Vector2 offset = PictureOffset(city.SourceData);
            if (offset == Vector2.zero) continue;
            result.Add(city, new Vector3(offset.x / picture.x * worldArea.width, 0,
                offset.y / picture.y * worldArea.height));
        }
        return result;
    }

    public static string DisplayName(City city) => DisplayName(city != null ? city.CityName : "");

    /// <summary>Название без номера города в начале: «2Оазис» → «Оазис».</summary>
    public static string DisplayName(string value)
    {
        value ??= "";
        int start = 0;
        while (start < value.Length && (char.IsDigit(value[start]) || char.IsWhiteSpace(value[start]))) start++;
        return value.Substring(start);
    }

#if UNITY_EDITOR
    /// <summary>Растёт при каждой правке ресурса в Inspector: открытая миникарта перестраивается сразу.</summary>
    [NonSerialized] public int Revision;

    private void OnValidate()
    {
        Revision++;
        if (cityOffsets == null) return;
        foreach (var entry in cityOffsets)
            if (entry != null) entry.name = entry.city != null ? DisplayName(entry.city.cityName) : "—";
    }
#endif
}
