using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;

// Модуль AR ничего не знает о GPS: он подписан только на события LocationManager.
// Внутри зоны включает surface tracking и режим размещения, вне зоны — выключает.
// Уже размещённые объекты при выходе из зоны не удаляются.
public class ArPlacementController : MonoBehaviour
{
    [SerializeField] private LocationManager locationManager;
    [SerializeField] private ContentLibrary contentLibrary;
    [SerializeField] private float placementGap = 0.005f; // м, мелкий зазор над плоскостью

    public event Action<string> HintChanged;
    public event Action<int> PlacedCountChanged;
    public event Action<GameObject> SelectionChanged;

    public bool IsPlacementMode { get; private set; }
    public Poi ActivePoi { get; private set; }
    public int PlacedCount => placed.Count;
    public GameObject SelectedObject { get; private set; }
    public IReadOnlyList<GameObject> PlacedObjects => placed;
    public string Hint { get; private set; } = "Вне зоны размещения";
    public string Blocker { get; private set; } = string.Empty;

    private ARPlaneManager planeManager;
    private ARRaycastManager raycastManager;
    private readonly List<GameObject> placed = new List<GameObject>();
    private readonly Dictionary<string, GameObject> lastPlacedByPoi = new Dictionary<string, GameObject>();
    private readonly Dictionary<GameObject, string> placedPoiId = new Dictionary<GameObject, string>();

    // Объект принадлежит активной POI (только с такими можно взаимодействовать)
    private bool IsInActivePoi(GameObject obj)
    {
        if (obj == null || ActivePoi == null) return false;
        return placedPoiId.TryGetValue(obj, out string poiId) && poiId == ActivePoi.id;
    }
    private static readonly List<ARRaycastHit> hits = new List<ARRaycastHit>();

    // Находит менеджеры AR и сцены, выключает поиск плоскостей до входа в зону
    private void Awake()
    {
        if (locationManager == null) locationManager = FindFirstObjectByType<LocationManager>();
        if (contentLibrary == null) contentLibrary = FindFirstObjectByType<ContentLibrary>();

        planeManager = FindFirstObjectByType<ARPlaneManager>();
        raycastManager = FindFirstObjectByType<ARRaycastManager>();

        if (planeManager == null)
            Blocker = "нет ARPlaneManager";
        else
            SetPlaneDetection(false);

        if (raycastManager == null)
            Blocker = "нет ARRaycastManager";
    }

    // Включает расширенный ввод касаний
    private void OnEnable()
    {
        EnhancedTouchSupport.Enable();
    }

    // Выключает расширенный ввод касаний
    private void OnDisable()
    {
        EnhancedTouchSupport.Disable();
    }

    // Подписка на события зон; если пользователь уже в зоне, сразу включает размещение
    private void Start()
    {
        if (locationManager == null)
        {
            Blocker = "нет LocationManager";
            SetHint("LocationManager не найден");
            return;
        }

        locationManager.ZoneEntered += OnZoneEntered;
        locationManager.ZoneExited += OnZoneExited;

        // Сцена могла загрузиться, когда пользователь уже стоит в зоне
        if (locationManager.ActivePoi != null) OnZoneEntered(locationManager.ActivePoi);
    }

    // Отписка от событий зон
    private void OnDestroy()
    {
        if (locationManager == null) return;
        locationManager.ZoneEntered -= OnZoneEntered;
        locationManager.ZoneExited -= OnZoneExited;
    }

    // ---------- Реакция на события LocationManager ----------

    // Вход в зону: включает плоскости и размещение, выбирает последний объект этой POI
    private void OnZoneEntered(Poi poi)
    {
        ActivePoi = poi;
        IsPlacementMode = true;
        SetPlaneDetection(true);
        SetHint($"Зона «{poi.name}»: наведите камеру на поверхность и тапните по плоскости");

        // По умолчанию выбран последний созданный в этой POI объект
        lastPlacedByPoi.TryGetValue(poi.id, out GameObject last);
        SetSelected(last);
    }

    // Выход из зоны: выключает плоскости и размещение, снимает выбор
    private void OnZoneExited(Poi poi)
    {
        ActivePoi = null;
        IsPlacementMode = false;
        SetPlaneDetection(false);
        SetSelected(null);
        SetHint("Вне зоны размещения: размещение заблокировано");
    }

    // ---------- Surface tracking ----------

    // Включает/выключает поиск плоскостей и их отображение
    private void SetPlaneDetection(bool on)
    {
        if (planeManager == null) return;

        planeManager.enabled = on;
        planeManager.SetTrackablesActive(on); // скрыть/показать найденные плоскости
    }

    // ---------- Размещение по тапу ----------

    // Обрабатывает начало тапа: выбрать объект или поставить новый
    private void Update()
    {
        if (!IsPlacementMode) return;
        if (Touch.activeTouches.Count == 0) return;

        foreach (var touch in Touch.activeTouches)
        {
            if (touch.phase != UnityEngine.InputSystem.TouchPhase.Began) continue;
            if (IsPointerOverUI(touch.screenPosition)) continue;

            // Тап по уже размещённому объекту — делаем его активным, по пустому месту — ставим новый
            if (TrySelectAt(touch.screenPosition)) break;

            TryPlace(touch.screenPosition);
            break;
        }
    }

    // Тап по UI не должен размещать контент
    private static bool IsPointerOverUI(Vector2 screenPosition)
    {
        if (EventSystem.current == null) return false;

        var eventData = new PointerEventData(EventSystem.current) { position = screenPosition };
        var results = new List<RaycastResult>();
        EventSystem.current.RaycastAll(eventData, results);

        return results.Count > 0;
    }

    // Возвращает true, если тап попал в любой размещённый объект:
    // свой объект — выбирается, чужой (другая POI) — просто гасит тап, без спавна и без выбора.
    private bool TrySelectAt(Vector2 screenPosition)
    {
        var camera = Camera.main;
        if (camera == null || placed.Count == 0) return false;

        GameObject target = null;
        float bestDepth = float.MaxValue;

        foreach (var obj in placed)
        {
            if (obj == null) continue;

            var renderers = obj.GetComponentsInChildren<Renderer>();
            foreach (var renderer in renderers)
            {
                if (!TryScreenRect(renderer.bounds, camera, out Rect rect, out float depth)) continue;
                if (!rect.Contains(screenPosition)) continue;

                if (depth < bestDepth)
                {
                    bestDepth = depth;
                    target = obj;
                }
            }
        }

        if (target == null) return false;

        // Объект чужой POI: тап съеден, новый объект не спавним и выбор не меняем
        if (!IsInActivePoi(target))
        {
            SetHint("Это объект другой метки: взаимодействие только в своей зоне");
            return true;
        }

        // Повторный тап по активному объекту снимает выделение — активных нет
        if (target == SelectedObject)
        {
            SetSelected(null);
            SetHint("Выделение снято");
            return true;
        }

        SetSelected(target);
        SetHint("Объект выбран: кнопка «Удалить» под ним");
        return true;
    }

    // ---------- Выбор и удаление ----------

    // Делает объект активным (null — снять выделение); чужие POI и не-размещённые отбрасываются
    public void SetSelected(GameObject obj)
    {
        if (obj != null && (!placed.Contains(obj) || !IsInActivePoi(obj))) obj = null;
        if (SelectedObject == obj) return;

        SelectedObject = obj;
        SelectionChanged?.Invoke(obj);
    }

    // Удаляет выбранный объект (кнопка «Удалить» в вспомогательном UI)
    public void DeleteSelected()
    {
        if (SelectedObject == null) return;

        var target = SelectedObject;
        placed.Remove(target);
        placedPoiId.Remove(target);
        Destroy(target);

        SetSelected(null);
        PlacedCountChanged?.Invoke(placed.Count);
        SetHint($"Объект удалён. Осталось: {placed.Count}");
    }

    // Экранный прямоугольник объекта + его глубина (для выбора ближайшего)
    public static bool TryScreenRect(Bounds bounds, Camera camera, out Rect rect, out float depth)
    {
        const float padding = 24f; // px, чтобы попадать пальцем по мелкому объекту

        Vector3 center = bounds.center;
        Vector3 extents = bounds.extents;

        float minX = float.MaxValue, minY = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue;
        depth = float.MaxValue;

        for (int i = 0; i < 8; i++)
        {
            var corner = center + new Vector3(
                (i & 1) == 0 ? -extents.x : extents.x,
                (i & 2) == 0 ? -extents.y : extents.y,
                (i & 4) == 0 ? -extents.z : extents.z);

            Vector3 screen = camera.WorldToScreenPoint(corner);
            if (screen.z <= 0f) continue; // за камерой

            minX = Mathf.Min(minX, screen.x);
            maxX = Mathf.Max(maxX, screen.x);
            minY = Mathf.Min(minY, screen.y);
            maxY = Mathf.Max(maxY, screen.y);
            depth = Mathf.Min(depth, screen.z);
        }

        if (minX > maxX || minY > maxY || depth == float.MaxValue)
        {
            rect = default;
            return false;
        }

        rect = Rect.MinMaxRect(minX - padding, minY - padding, maxX + padding, maxY + padding);
        return true;
    }

    // Ставит объект на плоскость через AR-рейкаст и делает его активным
    private void TryPlace(Vector2 screenPosition)
    {
        if (raycastManager == null)
        {
            SetHint("ARRaycastManager не найден в сцене");
            return;
        }

        hits.Clear();
        if (!raycastManager.Raycast(screenPosition, hits, TrackableType.PlaneWithinPolygon))
        {
            SetHint("Плоскость не найдена: наведите камеру на пол или стол");
            return;
        }

        var hit = hits[0];
        Vector3 position = hit.pose.position;

        string contentId = ActivePoi != null ? ActivePoi.contentId : "cube";
        Color color = ParseColor(ActivePoi != null ? ActivePoi.color : null,
                                 ActivePoi != null ? ActivePoi.id : null);

        var content = contentLibrary != null
            ? contentLibrary.Spawn(contentId, color, position, FaceCameraRotation())
            : null;

        if (content == null)
        {
            SetHint("ContentLibrary не найден в сцене");
            return;
        }

        // Поставить объект на плоскость, а не центром в неё: поднимаем на высоту низа
        if (TryGetBottomY(content, out float bottomY))
            content.transform.position += Vector3.up * (position.y - bottomY + placementGap);

        placed.Add(content);
        placedPoiId[content] = ActivePoi != null ? ActivePoi.id : string.Empty;

        if (ActivePoi != null) lastPlacedByPoi[ActivePoi.id] = content;

        SetSelected(content);
        PlacedCountChanged?.Invoke(placed.Count);

        SetHint($"Размещено: {placed.Count}. Тап по объекту — выбрать, по пустому месту — добавить");
    }

    // Цвет метки хранится строкой '#RRGGBB' (выбирается при создании POI).
    // Старые метки без цвета получают свой оттенок из id, чтобы не сливались.
    private static Color ParseColor(string colorHex, string seed)
    {
        if (!string.IsNullOrEmpty(colorHex) && ColorUtility.TryParseHtmlString(colorHex, out Color color))
            return color;

        if (!string.IsNullOrEmpty(seed))
        {
            int hash = seed.GetHashCode() & 0x7fffffff;
            float hue = (hash % 360) / 360f;
            return Color.HSVToRGB(hue, 0.75f, 0.95f);
        }

        return Color.cyan;
    }

    // Низ объекта в мире (по рендерерам), чтобы объект стоял на плоскости
    // Проверка, что низ объекта в мире найден (используется для посадки на плоскость)
    private static bool TryGetBottomY(GameObject go, out float bottomY)
    {
        bottomY = 0f;
        bool found = false;

        foreach (var renderer in go.GetComponentsInChildren<Renderer>())
        {
            float min = renderer.bounds.min.y;
            if (!found || min < bottomY) bottomY = min;
            found = true;
        }

        return found;
    }

    // Clear: удалить все размещённые объекты со сцены
    public void ClearPlaced()
    {
        foreach (var obj in placed)
        {
            if (obj != null) Destroy(obj);
        }

        placed.Clear();
        lastPlacedByPoi.Clear();
        placedPoiId.Clear();
        SetSelected(null);
        PlacedCountChanged?.Invoke(0);
        SetHint("Все объекты удалены");
    }

    // Поворот объекта лицом к камере (только вокруг вертикали)
    private static Quaternion FaceCameraRotation()
    {
        var camera = Camera.main;
        if (camera == null) return Quaternion.identity;

        Vector3 forward = camera.transform.forward;
        forward.y = 0f;

        return forward.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(forward)
            : Quaternion.identity;
    }

    // Меняет текст подсказки и сообщает об этом UI
    private void SetHint(string hint)
    {
        Hint = hint;
        HintChanged?.Invoke(hint);
    }
}
