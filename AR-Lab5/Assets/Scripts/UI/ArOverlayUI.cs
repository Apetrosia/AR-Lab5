using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;

// Вспомогательный UI AR-сессии (лаба 6):
//  1) сообщение о поиске якорей/поверхностей, пока приложение настраивается;
//  2) рамка вокруг выбранного объекта и стрелка-указатель, если он вне поля зрения;
//  3) вся графика пропадает, когда объект найден (стрелка — через arrowHideDelay);
//  4) под найденным объектом появляется кнопка «Удалить».
// Вне зоны POI ничего из этого не показывается.
public class ArOverlayUI : MonoBehaviour
{
    [SerializeField] private ArPlacementController placement;
    [SerializeField] private LocationManager locationManager;
    [SerializeField] private Sprite arrowSprite;
    [SerializeField] private float edgePadding = 48f;   // px от края экрана для стрелки
    [SerializeField] private float screenPadding = 24f; // px, объект считается видимым с этим запасом

    private ARPlaneManager planeManager;
    private Canvas canvas;
    private Font font;

    private GameObject scanPanel;
    private Text scanText;
    private GameObject frameRoot;
    private readonly List<RectTransform> frameBars = new List<RectTransform>();
    private RectTransform arrowRect;
    private GameObject arrowRoot;
    private RectTransform deleteRect;
    private GameObject deleteRoot;

    private bool hasPlaneOnce;

    // Находит компоненты сцены, берёт системный шрифт и строит вспомогательный UI
    private void Awake()
    {
        if (placement == null) placement = FindFirstObjectByType<ArPlacementController>();
        if (locationManager == null) locationManager = FindFirstObjectByType<LocationManager>();

        planeManager = FindFirstObjectByType<ARPlaneManager>();

        font = Font.CreateDynamicFontFromOSFont(
            new[] { "Roboto", "Arial", "Droid Sans", "Segoe UI", "Liberation Sans" }, 26);

        if (font == null)
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        BuildUI();
    }

    // Снимает подписку на кнопку, чтобы не оставалось висячих ссылок
    private void OnDestroy()
    {
        if (deleteRoot != null)
        {
            var button = deleteRoot.GetComponentInChildren<Button>();
            if (button != null) button.onClick.RemoveAllListeners();
        }
    }

    // Каждый кадр: сообщение о настройке + графика выбранного объекта
    private void Update()
    {
        UpdateScanMessage();
        UpdateSelectionGraphics();
    }

    // ---------- 1. Сообщение о процессе настройки/поиска ----------

    // Решает, показывать ли «Настраиваю AR-сессию…» и «Ищу поверхности…»
    private void UpdateScanMessage()
    {
        if (scanPanel == null) return;

        bool zoneActive = placement != null && placement.IsPlacementMode;

        if (planeManager != null && planeManager.enabled && planeManager.trackables.count > 0)
            hasPlaneOnce = true;

        string message = null;

        if (ARSession.state != ARSessionState.SessionTracking && ARSession.state != ARSessionState.SessionInitializing)
            message = "Настраиваю AR-сессию…";
        else if (zoneActive && !hasPlaneOnce)
            message = "Ищу поверхности — медленно водите камерой по полу или столу";

        bool show = message != null;
        if (scanPanel.activeSelf != show) scanPanel.SetActive(show);
        if (show) scanText.text = message;
    }

    // ---------- 2-4. Рамка, стрелка, кнопка удаления ----------

    // Рамка и кнопка — только когда объект в кадре; иначе стрелка к нему
    private void UpdateSelectionGraphics()
    {
        var camera = Camera.main;
        bool zoneActive = placement != null && placement.IsPlacementMode;
        var selected = placement != null ? placement.SelectedObject : null;

        if (!zoneActive || camera == null || selected == null)
        {
            HideSelectionGraphics();
            return;
        }

        bool visible = TryGetScreenRect(selected, camera, out Rect rect);

        if (!visible)
        {
            // Объект вне поля зрения: показываем стрелку в его сторону
            Vector3 world = selected.transform.position;
            Vector2 anchor = camera.WorldToScreenPoint(world);
            if (camera.WorldToViewportPoint(world).z < 0f)
                anchor = ScreenCenter - (anchor - ScreenCenter); // объект за спиной

            Vector2 dir = (anchor - ScreenCenter).normalized;
            if (dir.sqrMagnitude < 0.0001f) dir = Vector2.up;

            Rect safe = SafeRect();
            Vector2 pos = PointOnBorder(safe, dir, edgePadding);

            SetActive(arrowRoot, true);
            arrowRect.sizeDelta = new Vector2(140f, 140f) / ScaleFactor;
            arrowRect.anchoredPosition = ToCanvas(pos);
            // arrow.png нарисована стрелкой вправо: поворачиваем прямо по направлению
            float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
            arrowRect.localEulerAngles = new Vector3(0f, 0f, angle);

            SetActive(frameRoot, false);
            SetActive(deleteRoot, false);
            return;
        }

        // Объект на экране: рамка и кнопка появляются, стрелка пропадает сразу
        SetActive(frameRoot, true);
        UpdateFrame(rect);

        SetActive(deleteRoot, true);
        UpdateDeleteButton(rect);

        SetActive(arrowRoot, false);
    }

    // Скрывает рамку, стрелку и кнопку удаления
    private void HideSelectionGraphics()
    {
        SetActive(frameRoot, false);
        SetActive(arrowRoot, false);
        SetActive(deleteRoot, false);
    }

    // Включает/выключает GameObject только при реальной смене состояния
    private static void SetActive(GameObject go, bool active)
    {
        if (go != null && go.activeSelf != active) go.SetActive(active);
    }

    // Прямоугольник объекта на экране (с запасом screenPadding)
    // Экранный прямоугольник объекта и признак, что он виден на экране
    private bool TryGetScreenRect(GameObject obj, Camera camera, out Rect rect)
    {
        rect = default;
        bool found = false;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;

        foreach (var renderer in obj.GetComponentsInChildren<Renderer>())
        {
            if (!ArPlacementController.TryScreenRect(renderer.bounds, camera, out Rect r, out float depth)) continue;
            if (depth <= 0f) continue;

            minX = Mathf.Min(minX, r.xMin);
            minY = Mathf.Min(minY, r.yMin);
            maxX = Mathf.Max(maxX, r.xMax);
            maxY = Mathf.Max(maxY, r.yMax);
            found = true;
        }

        if (!found) return false;

        rect = Rect.MinMaxRect(minX - screenPadding, minY - screenPadding, maxX + screenPadding, maxY + screenPadding);

        // Объект считается видимым, если его прямоугольник пересекает экран
        return rect.xMax > 0f && rect.yMax > 0f && rect.xMin < Screen.width && rect.yMin < Screen.height;
    }

    // Раскладывает 8 полосок рамки по четырём углам экранного прямоугольника
    private void UpdateFrame(Rect screenRect)
    {
        Rect local = screenRect; // работаем в пикселях экрана, размеры переводим в canvas
        float thickness = 5f;
        float armLength = Mathf.Min(local.width, local.height) * 0.35f;

        // 4 угла по 2 полоски = 8 прямоугольников
        SetBar(0, new Vector2(local.xMin, local.yMax - thickness), new Vector2(armLength, thickness));              // верх-лево горизонт
        SetBar(1, new Vector2(local.xMin, local.yMax - armLength), new Vector2(thickness, armLength));              // верх-лево верт
        SetBar(2, new Vector2(local.xMax - armLength, local.yMax - thickness), new Vector2(armLength, thickness));  // верх-право горизонт
        SetBar(3, new Vector2(local.xMax - thickness, local.yMax - armLength), new Vector2(thickness, armLength));  // верх-право верт
        SetBar(4, new Vector2(local.xMin, local.yMin), new Vector2(armLength, thickness));                          // низ-лево горизонт
        SetBar(5, new Vector2(local.xMin, local.yMin), new Vector2(thickness, armLength));                          // низ-лево верт
        SetBar(6, new Vector2(local.xMax - armLength, local.yMin), new Vector2(armLength, thickness));              // низ-право горизонт
        SetBar(7, new Vector2(local.xMax - thickness, local.yMin), new Vector2(thickness, armLength));              // низ-право верт
    }

    // Ставит одну полоску рамки по нижнему левому углу и размеру (пиксели)
    private void SetBar(int index, Vector2 bottomLeft, Vector2 size)
    {
        var bar = frameBars[index];
        bar.sizeDelta = size / ScaleFactor;
        bar.anchoredPosition = ToCanvas(bottomLeft + size * 0.5f);
    }

    // Ставит кнопку «Удалить» под объектом, прижимая её к safe area
    private void UpdateDeleteButton(Rect screenRect)
    {
        var size = new Vector2(320f, 110f);
        Vector2 center = new Vector2(screenRect.center.x, screenRect.yMin - 90f);

        Rect safe = SafeRect();
        center.x = Mathf.Clamp(center.x, safe.xMin + size.x * 0.5f, safe.xMax - size.x * 0.5f);
        center.y = Mathf.Clamp(center.y, safe.yMin + size.y * 0.5f, safe.yMax - size.y * 0.5f);

        deleteRect.sizeDelta = size / ScaleFactor;
        deleteRect.anchoredPosition = ToCanvas(center);
    }

    // ---------- Геометрия экрана ----------

    private float ScaleFactor => canvas != null && canvas.scaleFactor > 0f ? canvas.scaleFactor : 1f;

    private static Vector2 ScreenCenter => new Vector2(Screen.width, Screen.height) * 0.5f;

    // Safe area экрана с запасным вариантом на весь экран
    private static Rect SafeRect()
    {
        Rect safe = Screen.safeArea;
        if (safe.width <= 0f || safe.height <= 0f) safe = new Rect(0f, 0f, Screen.width, Screen.height);
        return safe;
    }

    // Перевод экранных пикселей в координаты canvas (центр экрана = ноль)
    // Перевод экранных пикселей в координаты canvas (центр экрана = ноль)
    private Vector2 ToCanvas(Vector2 screenPoint)
    {
        return (screenPoint - ScreenCenter) / ScaleFactor;
    }

    // Точка на границе прямоугольника в направлении dir, отступ inset
    // Точка на границе прямоугольника в направлении dir, отступ inset
    private static Vector2 PointOnBorder(Rect rect, Vector2 dir, float inset)
    {
        Rect inner = Rect.MinMaxRect(
            rect.xMin + inset, rect.yMin + inset,
            rect.xMax - inset, rect.yMax - inset);

        Vector2 center = inner.center;
        float halfW = inner.width * 0.5f;
        float halfH = inner.height * 0.5f;

        float tx = Mathf.Abs(dir.x) > 0.0001f ? halfW / Mathf.Abs(dir.x) : float.MaxValue;
        float ty = Mathf.Abs(dir.y) > 0.0001f ? halfH / Mathf.Abs(dir.y) : float.MaxValue;
        float t = Mathf.Min(tx, ty);

        return center + dir * t;
    }

    // ---------- Построение UI ----------

    // Создаёт canvas и все элементы вспомогательного UI в рантайме
    private void BuildUI()
    {
        var canvasGO = new GameObject("ArOverlayCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGO.transform.SetParent(transform, false);

        canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 110; // выше основного UI

        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        // Сообщение о поиске якорей поверх AR-сессии
        var scan = CreateRect("ScanMessage", canvasGO.transform);
        scan.anchorMin = Vector2.zero;
        scan.anchorMax = Vector2.one;
        scan.offsetMin = Vector2.zero;
        scan.offsetMax = Vector2.zero;

        var scanBg = scan.gameObject.AddComponent<Image>();
        scanBg.color = new Color(0f, 0f, 0f, 0.55f);
        scanBg.raycastTarget = false;

        scanText = CreateText("ScanText", scan, 34, TextAnchor.MiddleCenter, Color.white);
        scanPanel = scan.gameObject;

        // Рамка: 8 полосок (4 уголка)
        var frame = CreateRect("Frame", canvasGO.transform);
        frameRoot = frame.gameObject;

        for (int i = 0; i < 8; i++)
        {
            var bar = CreateRect("Bar" + i, frame);
            var image = bar.gameObject.AddComponent<Image>();
            image.color = new Color(0.2f, 0.95f, 1f, 0.95f);
            image.raycastTarget = false;
            frameBars.Add(bar);
        }

        frameRoot.SetActive(false);

        // Стрелка-указатель на выбранный объект
        var arrow = CreateRect("Arrow", canvasGO.transform);
        arrowRoot = arrow.gameObject;

        var arrowImage = arrow.gameObject.AddComponent<Image>();
        arrowImage.sprite = arrowSprite;
        arrowImage.color = Color.white;
        arrowImage.raycastTarget = false;
        arrowImage.preserveAspect = true;

        arrowRect = arrow;
        arrowRoot.SetActive(false);

        // Кнопка «Удалить» под выбранным объектом
        var del = CreateRect("DeleteButton", canvasGO.transform);
        deleteRoot = del.gameObject;
        deleteRect = del;

        var delImage = del.gameObject.AddComponent<Image>();
        delImage.color = new Color(0.75f, 0.15f, 0.15f, 0.95f);

        var delButton = del.gameObject.AddComponent<Button>();
        delButton.targetGraphic = delImage;
        delButton.onClick.AddListener(() => placement?.DeleteSelected());

        var delLabel = CreateText("Label", del, 30, TextAnchor.MiddleCenter, Color.white);
        delLabel.text = "Удалить";

        deleteRoot.SetActive(false);
    }

    // Создаёт RectTransform с якорем и точкой привязки в центре
    private RectTransform CreateRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);

        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = Vector2.zero;

        return rt;
    }

    // Создаёт Text на весь родитель с системным шрифтом
    private Text CreateText(string name, Transform parent, int fontSize, TextAnchor alignment, Color color)
    {
        var rt = CreateRect(name, parent);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(24, 24);
        rt.offsetMax = new Vector2(-24, -24);

        var text = rt.gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = fontSize;
        text.alignment = alignment;
        text.color = color;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;

        return text;
    }
}
