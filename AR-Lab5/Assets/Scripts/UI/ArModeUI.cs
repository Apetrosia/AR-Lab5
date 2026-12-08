using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.ARFoundation;

// UI AR-режима: статус, ближайшие метки и кнопки без логов.
// Раскладка адаптивная: масштаб по ширине экрана (Fold 7 outer 1080x2520 и т.п.)
// + учёт safe area (вырез камеры, системные панели).
public class ArModeUI : MonoBehaviour
{
    [SerializeField] private float mockStepMeters = 10f;
    [SerializeField] private float refreshInterval = 0.25f;

    private LocationManager locationManager;
    private MockLocationProvider mock;
    private ArPlacementController placement;
    private Font font;

    private RectTransform safeAreaRoot;
    private Text statusText;
    private Text nearestText;
    private Text hintText;
    private Text sourceToggleLabel;
    private GameObject mockControls;

    private float refreshTimer;
    private Rect lastSafeArea;

    // Находит сервисы, берёт системный шрифт и строит UI
    private void Awake()
    {
        locationManager = FindFirstObjectByType<LocationManager>();
        mock = FindFirstObjectByType<MockLocationProvider>();
        placement = FindFirstObjectByType<ArPlacementController>();

        // Системный шрифт: в TMP-ассетах проекта нет кириллицы, а тут она нужна.
        font = Font.CreateDynamicFontFromOSFont(
            new[] { "Roboto", "Arial", "Droid Sans", "Segoe UI", "Liberation Sans" }, 28);

        if (font == null)
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        BuildUI();
        ApplySafeArea();
    }

    // Прячет шаблонное меню AR, подписывается на события и обновляет экран
    private void Start()
    {
        SuppressTemplateUI();

        if (placement != null)
        {
            placement.HintChanged += OnHintChanged;
            placement.PlacedCountChanged += _ => Refresh();
            OnHintChanged(placement.Hint);
        }

        if (locationManager != null)
            locationManager.NearestUpdated += OnNearest;

        Refresh();
    }

    // Отписка от событий при удалении
    private void OnDestroy()
    {
        if (placement != null) placement.HintChanged -= OnHintChanged;
        if (locationManager != null) locationManager.NearestUpdated -= OnNearest;
    }

    // Раз в refreshInterval обновляет safe area, режим кнопок и тексты
    private void Update()
    {
        ApplySafeArea();

        if (locationManager == null) return;

        if (mockControls != null)
        {
            bool wantMock = mock != null && locationManager.IsMock;
            if (mockControls.activeSelf != wantMock) mockControls.SetActive(wantMock);
        }

        refreshTimer += Time.unscaledDeltaTime;
        if (refreshTimer < refreshInterval) return;

        refreshTimer = 0f;
        Refresh();
    }

    // ---------- Safe area ----------

    // Внешний экран Fold 7: вырез камеры сверху, системные жесты снизу.
    // Подгоняет корневой узел UI под Screen.safeArea (вырез и системные панели)
    private void ApplySafeArea()
    {
        if (safeAreaRoot == null) return;

        Rect area = Screen.safeArea;
        if (area == lastSafeArea) return;
        lastSafeArea = area;

        if (Screen.width <= 0 || Screen.height <= 0) return;

        safeAreaRoot.anchorMin = new Vector2(area.xMin / Screen.width, area.yMin / Screen.height);
        safeAreaRoot.anchorMax = new Vector2(area.xMax / Screen.width, area.yMax / Screen.height);
        safeAreaRoot.offsetMin = Vector2.zero;
        safeAreaRoot.offsetMax = Vector2.zero;
    }

    // Шаблонное меню AR-шаблона не нужно: размещаем контент метки, а не префабы из меню.
    // Отключает лишние компоненты AR-шаблона (меню спавна, coaching, debug)
    private void SuppressTemplateUI()
    {
        foreach (var behaviour in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (behaviour == null) continue;

            string typeName = behaviour.GetType().Name;
            if (typeName == "ARInteractorSpawnTrigger" || typeName == "ObjectSpawner")
                behaviour.enabled = false;
        }

        var templateMenu = FindFirstObjectByType<UnityEngine.XR.Templates.AR.ARTemplateMenuManager>();
        if (templateMenu != null)
        {
            templateMenu.enabled = false;
            if (templateMenu.objectMenu != null) templateMenu.objectMenu.SetActive(false);
            if (templateMenu.modalMenu != null) templateMenu.modalMenu.SetActive(false);
        }

        var debugMenu = FindFirstObjectByType<ARDebugMenu>();
        if (debugMenu != null) debugMenu.gameObject.SetActive(false);

        foreach (string name in new[] { "Coaching UI", "Greeting Prompt" })
        {
            var go = GameObject.Find(name);
            if (go != null) go.SetActive(false);
        }
    }

    // ---------- Данные ----------

    // Показывает подсказку режима размещения
    private void OnHintChanged(string hint)
    {
        if (hintText != null) hintText.text = hint;
    }

    // Перерисовывает список ближайших меток
    private void OnNearest(System.Collections.Generic.IReadOnlyList<PoiDistance> list)
    {
        if (nearestText == null) return;

        var sb = new StringBuilder("Ближайшие метки:\n");
        if (list.Count == 0) sb.Append("  в радиусе видимости нет");

        for (int i = 0; i < list.Count; i++)
            sb.AppendLine($"{i + 1}. {list[i].poi.name}  {list[i].distance:F1} м  (r={list[i].poi.radius:F0})");

        nearestText.text = sb.ToString();
    }

    // Обновляет тексты статуса и надпись на кнопке источника координат
    private void Refresh()
    {
        if (locationManager == null) return;

        string mode = placement == null
            ? "AR module missing"
            : placement.IsPlacementMode
                ? $"Размещение активно: {placement.ActivePoi?.name}"
                : "Размещение заблокировано";

        var sb = new StringBuilder();
        sb.AppendLine($"Ready: {locationManager.IsReady}");
        sb.AppendLine("Source: " + locationManager.SourceInfo);
        sb.AppendLine($"Lat: {locationManager.CurrentLat:F6}");
        sb.AppendLine($"Lon: {locationManager.CurrentLon:F6}");
        sb.AppendLine($"Accuracy: {locationManager.Accuracy:F1} m");
        sb.AppendLine("POIs saved: " + locationManager.Pois.Count);
        sb.AppendLine(mode);
        sb.AppendLine("Размещено объектов: " + (placement != null ? placement.PlacedCount : 0));
        statusText.text = sb.ToString();

        if (sourceToggleLabel != null)
            sourceToggleLabel.text = locationManager.IsMock ? "Use GPS" : "Use buttons";
    }

    // ---------- Построение UI ----------

    // Создаёт canvas и все элементы UI в рантайме
    private void BuildUI()
    {
        var canvasGO = new GameObject("ArModeCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        // Масштаб по ширине: на вытянутых экранах (Fold 7 outer 21:9) UI не раздувается
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0f;

        safeAreaRoot = CreateRect("SafeArea", canvasGO.transform);
        safeAreaRoot.anchorMin = Vector2.zero;
        safeAreaRoot.anchorMax = Vector2.one;
        safeAreaRoot.offsetMin = Vector2.zero;
        safeAreaRoot.offsetMax = Vector2.zero;

        // Статус сверху слева, без логов
        var statusPanel = CreatePanel("Status", safeAreaRoot, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(0, 1), new Vector2(24, -24), new Vector2(680, 470), new Color(0, 0, 0, 0.55f));
        statusText = CreateText("StatusText", statusPanel, 26, TextAnchor.UpperLeft, Color.white);

        // Ближайшие метки
        var nearestPanel = CreatePanel("Nearest", safeAreaRoot, new Vector2(0, 1), new Vector2(0, 1),
            new Vector2(0, 1), new Vector2(24, -510), new Vector2(680, 320), new Color(0, 0, 0, 0.55f));
        nearestText = CreateText("NearestText", nearestPanel, 24, TextAnchor.UpperLeft, Color.white);

        // Кнопки внизу: ряд растянут по ширине, кнопки делят её поровну
        var buttonRow = CreateRect("Buttons", safeAreaRoot);
        buttonRow.anchorMin = new Vector2(0, 0);
        buttonRow.anchorMax = new Vector2(1, 0);
        buttonRow.pivot = new Vector2(0.5f, 0);
        buttonRow.offsetMin = new Vector2(24, 24);
        buttonRow.offsetMax = new Vector2(-24, 24 + 110);

        var layout = buttonRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 16;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = true;

        var sourceButton = CreateButtonInRow(buttonRow, "Use GPS", () => locationManager?.ToggleMockMode());
        sourceToggleLabel = sourceButton.GetComponentInChildren<Text>();

        CreateButtonInRow(buttonRow, "Put POI here", () => locationManager?.AddPoiHere());
        CreateButtonInRow(buttonRow, "Clear", ClearAll);

        // Подсказка режима размещения: во всю ширину над кнопками
        var hintPanel = CreatePanel("Hint", safeAreaRoot, new Vector2(0, 0), new Vector2(1, 0),
            new Vector2(0.5f, 0), Vector2.zero, Vector2.zero, new Color(0.95f, 0.55f, 0.10f, 0.92f));
        hintPanel.offsetMin = new Vector2(24, 150);
        hintPanel.offsetMax = new Vector2(-24, 270);
        hintText = CreateText("HintText", hintPanel, 30, TextAnchor.MiddleCenter, Color.black);

        // Кнопки-костыль для проверки зон (видны только в режиме кнопок)
        var mockPanel = CreatePanel("MockControls", safeAreaRoot, new Vector2(1, 0), new Vector2(1, 0),
            new Vector2(1, 0), new Vector2(-24, 286), new Vector2(420, 420), new Color(0, 0, 0, 0.45f));
        mockControls = mockPanel.gameObject;

        CreateButtonAt(mockPanel, "N", new Vector2(0.5f, 0.5f), new Vector2(0, 130), new Vector2(150, 100),
            () => MoveMock(mockStepMeters, 0));
        CreateButtonAt(mockPanel, "S", new Vector2(0.5f, 0.5f), new Vector2(0, -130), new Vector2(150, 100),
            () => MoveMock(-mockStepMeters, 0));
        CreateButtonAt(mockPanel, "W", new Vector2(0.5f, 0.5f), new Vector2(-140, 0), new Vector2(100, 150),
            () => MoveMock(0, -mockStepMeters));
        CreateButtonAt(mockPanel, "E", new Vector2(0.5f, 0.5f), new Vector2(140, 0), new Vector2(100, 150),
            () => MoveMock(0, mockStepMeters));

        mockControls.SetActive(false);
    }

    // Clear: убираем и метки, и все объекты на сцене
    private void ClearAll()
    {
        if (placement != null) placement.ClearPlaced();
        if (locationManager != null) locationManager.ClearAll();
        Refresh();
    }

    // Сдвигает эмуляцию на N/E метров и обновляет экран
    private void MoveMock(double north, double east)
    {
        if (mock == null) return;
        mock.MoveMeters(north, east);
        Refresh();
    }

    // Создаёт пустой RectTransform-узел внутри parent
    private RectTransform CreateRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    // Создаёт полупрозрачную панель с заданными якорями, размером и цветом
    private RectTransform CreatePanel(string name, RectTransform parent, Vector2 anchorMin, Vector2 anchorMax,
        Vector2 pivot, Vector2 position, Vector2 size, Color color)
    {
        var rt = CreateRect(name, parent);
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.pivot = pivot;
        rt.anchoredPosition = position;
        rt.sizeDelta = size;

        var image = rt.gameObject.AddComponent<Image>();
        image.color = color;

        return rt;
    }

    // Создаёт Text с системным шрифтом на всю площадь родителя
    private Text CreateText(string name, Transform parent, int fontSize, TextAnchor alignment, Color color)
    {
        var rt = CreateRect(name, parent);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(16, 16);
        rt.offsetMax = new Vector2(-16, -16);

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

    // Создаёт кнопку для HorizontalLayoutGroup (размер задаёт ряд)
    private Button CreateButtonInRow(Transform parent, string label, UnityEngine.Events.UnityAction onClick)
    {
        var rt = CreateRect("Btn_" + label, parent);

        var image = rt.gameObject.AddComponent<Image>();
        image.color = new Color(0.12f, 0.12f, 0.12f, 0.85f);

        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        if (onClick != null) button.onClick.AddListener(onClick);

        AddLabel(rt, label);
        return button;
    }

    // Создаёт кнопку с фиксированными якорем, позицией и размером
    private Button CreateButtonAt(Transform parent, string label, Vector2 anchor, Vector2 position,
        Vector2 size, UnityEngine.Events.UnityAction onClick)
    {
        var rt = CreateRect("Btn_" + label, parent);
        rt.anchorMin = anchor;
        rt.anchorMax = anchor;
        rt.pivot = anchor;
        rt.anchoredPosition = position;
        rt.sizeDelta = size;

        var image = rt.gameObject.AddComponent<Image>();
        image.color = new Color(0.12f, 0.12f, 0.12f, 0.85f);

        var button = rt.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        if (onClick != null) button.onClick.AddListener(onClick);

        AddLabel(rt, label);
        return button;
    }

    // Добавляет подпись по центру кнопки
    private void AddLabel(RectTransform buttonRect, string label)
    {
        var text = CreateText("Label", buttonRect, 24, TextAnchor.MiddleCenter, Color.white);
        text.text = label;
        text.rectTransform.offsetMin = new Vector2(6, 6);
        text.rectTransform.offsetMax = new Vector2(-6, -6);
    }
}
