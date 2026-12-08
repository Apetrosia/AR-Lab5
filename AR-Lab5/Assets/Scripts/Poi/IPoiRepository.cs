using System.Collections.Generic;

// Хранилище меток: чтение и запись списка POI.
public interface IPoiRepository
{
    string Info { get; }          // где лежат данные (для отладки)

    // Прочитать сохранённые метки (пустой список, если файла нет)
    List<Poi> Load();

    // Сохранить весь список меток
    void Save(List<Poi> pois);
}
