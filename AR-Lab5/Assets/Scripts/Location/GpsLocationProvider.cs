using System;
using System.Collections;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

// Координаты берутся из системного GPS телефона через Unity LocationService
// (на Android это android.location.LocationManager). ARCore/AR Foundation
// к получению координат отношения не имеют.
public class GpsLocationProvider : LocationProviderBase
{
    [SerializeField] private float desiredAccuracy = 10f;   // желаемая точность, м
    [SerializeField] private float updateDistance = 1f;     // минимальный шаг между фиксами, м
    [SerializeField] private float initTimeout = 45f;       // сколько ждать запуска сервиса, с
    [SerializeField] private float maxFixAge = 15f;         // фикс старше этого возраста не считается рабочим
    [SerializeField] private float retryInterval = 60f;     // перезапуск сервиса, если фиксов нет, с

    private bool ready;
    private string status = "not started";
    private float lastHeartbeat = -9999f;
    private float lastWatchdog = -9999f;
    private float staleSince = -1f;
    private float currentRestartDelay;

    public override bool IsReady => ready && HasFix;
    public override double Latitude => Input.location.lastData.latitude;
    public override double Longitude => Input.location.lastData.longitude;
    public override float Accuracy => Input.location.lastData.horizontalAccuracy;

    public override string Status
    {
        get
        {
            if (Input.location.status != LocationServiceStatus.Running)
                return $"{status}, service {Input.location.status}";

            if (!HasFix)
                return $"{status}, running, no fix yet";

            return $"{status}, acc {Accuracy:F0} m, fix age {FixAge:F0} s";
        }
    }

    // Возраст последнего фикса в секундах
    private double FixAge
    {
        get
        {
            double ts = Input.location.lastData.timestamp;
            if (ts <= 0) return 0; // платформа не сообщает время фикса
            return Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ts);
        }
    }

    private bool HasFix
    {
        get
        {
            if (Input.location.status != LocationServiceStatus.Running) return false;

            var d = Input.location.lastData;
            // пустой фикс: 0/0 — сервис запущен, но координат ещё нет
            if (Math.Abs(d.latitude) < 1e-7 && Math.Abs(d.longitude) < 1e-7) return false;

            return FixAge <= maxFixAge;
        }
    }

    // Инициализация GPS: разрешения, старт сервиса, ожидание первого фикса
    public override IEnumerator Init()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!HasLocationPermission())
        {
            status = "requesting permission";
            bool answered = false;
            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += _ => answered = true;
            callbacks.PermissionDenied += _ => answered = true;
            callbacks.PermissionDeniedAndDontAskAgain += _ => answered = true;

            // Android 12+: оба разрешения одним запросом
            Permission.RequestUserPermissions(
                new[] { Permission.FineLocation, Permission.CoarseLocation }, callbacks);

            float t0 = Time.realtimeSinceStartup;
            while (!answered && Time.realtimeSinceStartup - t0 < 60f)
                yield return null;
            yield return null;

            if (!HasLocationPermission())
            {
                status = "permission denied";
                Debug.LogError("Нет разрешения на геолокацию.");
                yield break;
            }
        }

        if (!Permission.HasUserAuthorizedPermission(Permission.FineLocation))
            Debug.LogWarning("Разрешение только приблизительное (COARSE): точность GPS будет низкой.");
#endif
        if (!Input.location.isEnabledByUser)
        {
            status = "location services OFF";
            Debug.LogError("Геолокация выключена в системе.");
            yield break;
        }

        status = "starting";
        lastRestartTime = Time.realtimeSinceStartup;
        Input.location.Start(desiredAccuracy, updateDistance);

        // Ждём запуск сервиса
        float start = Time.realtimeSinceStartup;
        while (Input.location.status == LocationServiceStatus.Initializing
               && Time.realtimeSinceStartup - start < initTimeout)
            yield return null;

        // Сервис не поднялся — дальше ждать бессмысленно
        if (Input.location.status == LocationServiceStatus.Failed ||
            Input.location.status == LocationServiceStatus.Stopped)
        {
            status = "start failed: " + Input.location.status;
            Debug.LogError("GPS не запустился, статус: " + Input.location.status);
            yield break;
        }

        // Ждём первый настоящий фикс. Init не завершаем, пока координат нет:
        // иначе LocationManager навсегда останется неготовым.
        while (!HasFix)
        {
            RestartIfStuck();

            if (Time.realtimeSinceStartup - lastHeartbeat > 15f)
            {
                lastHeartbeat = Time.realtimeSinceStartup;
                Debug.Log($"[GPS] ждём фикс: service {Input.location.status}, " +
                          $"lat {Input.location.lastData.latitude:F6}, lon {Input.location.lastData.longitude:F6}, " +
                          $"acc {Input.location.lastData.horizontalAccuracy:F0} m");
            }

            yield return null;
        }

        status = "ok";
        ready = true;
    }

    // ---------- Сторож после успешного старта ----------
    // Android может молча перестать присылать фиксы (сворачивание приложения,
    // энергосбережение, сбой провайдера). Тогда lastData просто замирает.
    // Сторож это ловит и перезапускает сервис.

    // Стартовая задержка перезапуска (не меньше retryInterval, но не менее 10 с)
    private void Awake()
    {
        currentRestartDelay = Mathf.Max(10f, retryInterval);
    }

    // Сторож: раз в секунду проверяет, что сервис жив и фиксы свежие
    private void Update()
    {
        if (!ready) return;
        if (Time.realtimeSinceStartup - lastWatchdog < 1f) return;
        lastWatchdog = Time.realtimeSinceStartup;

        if (Input.location.status != LocationServiceStatus.Running)
        {
            RestartService("service " + Input.location.status);
            return;
        }

        if (HasFix)
        {
            staleSince = -1f;
            currentRestartDelay = Mathf.Max(10f, retryInterval);
            return;
        }

        if (staleSince < 0) staleSince = Time.realtimeSinceStartup;

        if (Time.realtimeSinceStartup - staleSince >= currentRestartDelay)
        {
            RestartService("нет фикса " + Mathf.RoundToInt(currentRestartDelay) + " с");
            staleSince = -1f;
            currentRestartDelay = Mathf.Min(300f, currentRestartDelay * 2f);
        }
    }

    // Возврат из фона: Unity не перезапускает запрос обновлений сам,
    // поэтому после resume сервис надо поднять заново.
    // Возврат из фона срабатывает как сигнал перезапустить сервис
    private void OnApplicationPause(bool paused)
    {
        if (!paused) StartCoroutine(RestartOnResume());
    }

    // После resume ждёт два кадра (Android успевает остановить сервис) и перезапускает его
    private IEnumerator RestartOnResume()
    {
        yield return null;
        yield return null;

        if (!ready) yield break;

        RestartService("приложение вернулось из фона");
        staleSince = -1f;
    }

    // Перезапуск сервиса локации: Stop + Start с текущими настройками
    private void RestartService(string reason)
    {
        Debug.Log("[GPS] перезапуск: " + reason);
        Input.location.Stop();
        Input.location.Start(desiredAccuracy, updateDistance);
    }

    // Если сервис «завис» без фиксов, перезапускаем его
    private void RestartIfStuck()
    {
        if (retryInterval <= 0) return;
        if (Time.realtimeSinceStartup - lastRestartTime < retryInterval) return;

        lastRestartTime = Time.realtimeSinceStartup;
        Debug.LogWarning("[GPS] фиксов нет " + retryInterval + " с, перезапускаю сервис.");
        Input.location.Stop();
        Input.location.Start(desiredAccuracy, updateDistance);
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    private static bool HasLocationPermission() =>
        Permission.HasUserAuthorizedPermission(Permission.FineLocation) ||
        Permission.HasUserAuthorizedPermission(Permission.CoarseLocation);
#endif

    private float lastRestartTime = -9999f;

    // Останавливает сервис локации при выходе из приложения
    private void OnDestroy()
    {
        if (Input.location.status == LocationServiceStatus.Running ||
            Input.location.status == LocationServiceStatus.Initializing)
            Input.location.Stop();
        ready = false;
    }
}
