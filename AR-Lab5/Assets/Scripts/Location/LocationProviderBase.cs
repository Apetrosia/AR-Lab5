using System.Collections;
using UnityEngine;

// Базовый класс источника координат: GPS (реальный) или кнопки (эмуляция).
// LocationManager работает с любым провайдером через этот интерфейс.
public abstract class LocationProviderBase : MonoBehaviour
{
    // Источник готов отдавать координаты
    public abstract bool IsReady { get; }

    // Текущая широта, градусы
    public abstract double Latitude { get; }

    // Текущая долгота, градусы
    public abstract double Longitude { get; }

    public abstract float Accuracy { get; }   // горизонтальная точность, м

    // Запуск источника; корутина завершается, когда IsReady == true или источник сдался
    public abstract IEnumerator Init();

    // Человекочитаемое состояние источника для диагностики на экране
    public virtual string Status => string.Empty;
}
