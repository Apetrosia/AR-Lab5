using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Переходы между сценами по имени кнопки, без ручной привязки ссылок в инспекторе.
// GoToAR... -> сцена AR, GoToMap... -> сцена карты.
public class SceneNavigation : MonoBehaviour
{
    [SerializeField] private string arSceneName = "ARTest";
    [SerializeField] private string mapSceneName = "LocationTest";

    private void Awake()
    {
        foreach (var button in FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (button == null) continue;

            string name = button.gameObject.name;

            if (name.Contains("GoToAR"))
                button.onClick.AddListener(() => Load(arSceneName));
            else if (name.Contains("GoToMap"))
                button.onClick.AddListener(() => Load(mapSceneName));
        }
    }

    private static void Load(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName)) return;
        SceneManager.LoadScene(sceneName);
    }
}
