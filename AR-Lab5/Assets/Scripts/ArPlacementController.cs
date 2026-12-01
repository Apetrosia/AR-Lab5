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
    [SerializeField] private float placementOffset = 0.02f; // м над плоскостью

    public event Action<string> HintChanged;
    public event Action<int> PlacedCountChanged;

    public bool IsPlacementMode { get; private set; }
    public Poi ActivePoi { get; private set; }
    public int PlacedCount => placed.Count;
    public string Hint { get; private set; } = "Вне зоны размещения";
    public string Blocker { get; private set; } = string.Empty;

    private ARPlaneManager planeManager;
    private ARRaycastManager raycastManager;
    private readonly List<GameObject> placed = new List<GameObject>();
    private static readonly List<ARRaycastHit> hits = new List<ARRaycastHit>();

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

    private void OnEnable()
    {
        EnhancedTouchSupport.Enable();
    }

    private void OnDisable()
    {
        EnhancedTouchSupport.Disable();
    }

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

    private void OnDestroy()
    {
        if (locationManager == null) return;
        locationManager.ZoneEntered -= OnZoneEntered;
        locationManager.ZoneExited -= OnZoneExited;
    }

    // ---------- Реакция на события LocationManager ----------

    private void OnZoneEntered(Poi poi)
    {
        ActivePoi = poi;
        IsPlacementMode = true;
        SetPlaneDetection(true);
        SetHint($"Зона «{poi.name}»: наведите камеру на поверхность и тапните по плоскости");
    }

    private void OnZoneExited(Poi poi)
    {
        ActivePoi = null;
        IsPlacementMode = false;
        SetPlaneDetection(false);
        SetHint("Вне зоны размещения: размещение заблокировано");
    }

    // ---------- Surface tracking ----------

    private void SetPlaneDetection(bool on)
    {
        if (planeManager == null) return;

        planeManager.enabled = on;
        planeManager.SetTrackablesActive(on); // скрыть/показать найденные плоскости
    }

    // ---------- Размещение по тапу ----------

    private void Update()
    {
        if (!IsPlacementMode) return;
        if (Touch.activeTouches.Count == 0) return;

        foreach (var touch in Touch.activeTouches)
        {
            if (touch.phase != UnityEngine.InputSystem.TouchPhase.Began) continue;
            if (IsPointerOverUI(touch.screenPosition)) continue;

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
        Vector3 position = hit.pose.position + Vector3.up * placementOffset;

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

        placed.Add(content);
        PlacedCountChanged?.Invoke(placed.Count);

        SetHint($"Размещено: {placed.Count}. Тапните ещё раз, чтобы добавить");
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

    private static Quaternion FaceCameraRotation()    {
        var camera = Camera.main;
        if (camera == null) return Quaternion.identity;

        Vector3 forward = camera.transform.forward;
        forward.y = 0f;

        return forward.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(forward)
            : Quaternion.identity;
    }

    private void SetHint(string hint)
    {
        Hint = hint;
        HintChanged?.Invoke(hint);
    }
}
