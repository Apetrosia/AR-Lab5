using System;
using System.Collections.Generic;
using UnityEngine;

// Каталог контента, привязанного к меткам: contentId -> префаб.
// Если префаб не задан, создаётся простой примитив с цветом метки.
[Serializable]
public class ContentEntry
{
    public string contentId = "cube";
    public GameObject prefab;
    public Color color = new Color(0.2f, 0.8f, 1f, 1f);
}

public class ContentLibrary : MonoBehaviour
{
    [SerializeField] private List<ContentEntry> entries = new List<ContentEntry>();
    [SerializeField] private float primitiveSize = 0.2f; // м

    // Спавн контента без явного цвета: цвет берётся из записи каталога
    public GameObject Spawn(string contentId, Vector3 position, Quaternion rotation)
    {
        return Spawn(contentId, (Color?)null, position, rotation);
    }

    // Спавн контента: префаб из каталога, иначе примитив нужного типа и цвета
    public GameObject Spawn(string contentId, Color? color, Vector3 position, Quaternion rotation)
    {
        var entry = Find(contentId);

        if (entry != null && entry.prefab != null)
            return Instantiate(entry.prefab, position, rotation);

        Color finalColor = color ?? (entry != null ? entry.color : Color.cyan);
        return CreatePrimitive(contentId, position, rotation, finalColor);
    }

    // Ищет запись каталога по contentId без учёта регистра
    private ContentEntry Find(string contentId)
    {
        if (entries == null) return null;

        foreach (var e in entries)
        {
            if (e == null) continue;
            if (string.Equals(e.contentId, contentId, StringComparison.OrdinalIgnoreCase)) return e;
        }
        return null;
    }

    // Создаёт примитив по имени contentId (cube/sphere/cylinder/capsule/quad) и красит его
    private GameObject CreatePrimitive(string contentId, Vector3 position, Quaternion rotation, Color color)
    {
        string id = (contentId ?? string.Empty).ToLowerInvariant();

        PrimitiveType type = PrimitiveType.Cube;

        switch (id)
        {
            case "sphere": type = PrimitiveType.Sphere; break;
            case "cylinder": type = PrimitiveType.Cylinder; break;
            case "capsule": type = PrimitiveType.Capsule; break;
            case "quad": type = PrimitiveType.Quad; break;
        }

        var go = GameObject.CreatePrimitive(type);
        go.name = "Content_" + (string.IsNullOrEmpty(id) ? "cube" : id);
        go.transform.SetPositionAndRotation(position, rotation);
        go.transform.localScale = Vector3.one * primitiveSize;

        var collider = go.GetComponent<Collider>();
        if (collider != null) Destroy(collider); // не мешать AR-рейкастам

        var renderer = go.GetComponent<Renderer>();
        if (renderer != null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Sprites/Default");

            if (shader != null)
                renderer.material = new Material(shader) { color = color };
        }

        return go;
    }
}
