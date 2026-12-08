using UnityEngine;
using UnityEngine.UI;

// ARTest — единственная сцена. Кнопки перехода по имени (GoToAR...) остались на случай
// добавления других сцен, но карты больше нет.
public class SceneNavigation : MonoBehaviour
{
    [SerializeField] private string arSceneName = "ARTest";

    // На старте ищет кнопки с именем GoToAR... и вешает на них переход в AR-сцену
    private void Awake()
    {
        foreach (var button in FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (button == null) continue;

            if (button.gameObject.name.Contains("GoToAR"))
                button.onClick.AddListener(() => Load(arSceneName));
        }
    }

    // Загружает сцену по имени, если имя задано
    private static void Load(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName)) return;
        UnityEngine.SceneManagement.SceneManager.LoadScene(sceneName);
    }
}
