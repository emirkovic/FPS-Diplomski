using TMPro;
using UnityEngine;
using UnityEngine.UI;

// The "Press E to drive" prompt, and while the player is in a vehicle a line of controls and the
// vehicle's health bar.
public class VehicleHud : MonoBehaviour
{
    TMP_Text prompt;
    TMP_Text hint;
    GameObject healthBar;
    RectTransform healthFill;
    Image healthFillImage;
    TMP_Text healthLabel;
    float shownHealth = -1f;
    float flashUntil;

    public static VehicleHud Create()
    {
        Canvas canvas = FindOverlayCanvas();
        if (!canvas)
        {
            GameObject canvasObject = new GameObject("Vehicle HUD Canvas");
            canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            UnityEngine.UI.CanvasScaler scaler = canvasObject.AddComponent<UnityEngine.UI.CanvasScaler>();
            scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
        }

        GameObject root = new GameObject("Vehicle HUD", typeof(RectTransform));
        RectTransform rect = (RectTransform)root.transform;
        rect.SetParent(canvas.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        VehicleHud hud = root.AddComponent<VehicleHud>();
        hud.prompt = MakeText(rect, "Prompt", 0.36f, 34f);
        hud.hint = MakeText(rect, "Controls", 0.05f, 22f);
        hud.MakeHealthBar(rect);
        hud.Show(null, null);
        hud.ShowHealth(null);
        return hud;
    }

    // A bar at the bottom of the screen with the vehicle's name over it.
    void MakeHealthBar(RectTransform parent)
    {
        healthBar = new GameObject("Vehicle Health", typeof(RectTransform));
        RectTransform rect = (RectTransform)healthBar.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.11f);
        rect.sizeDelta = new Vector2(380f, 16f);

        Image back = healthBar.AddComponent<Image>();
        back.color = new Color(0f, 0f, 0f, 0.55f);
        back.raycastTarget = false;

        GameObject fill = new GameObject("Fill", typeof(RectTransform));
        healthFill = (RectTransform)fill.transform;
        healthFill.SetParent(rect, false);
        healthFill.anchorMin = Vector2.zero;
        healthFill.anchorMax = Vector2.one;
        healthFill.offsetMin = new Vector2(3f, 3f);
        healthFill.offsetMax = new Vector2(-3f, -3f);
        healthFill.pivot = new Vector2(0f, 0.5f);
        healthFillImage = fill.AddComponent<Image>();
        healthFillImage.raycastTarget = false;

        healthLabel = MakeText(rect, "Name", 1f, 20f);
        RectTransform label = (RectTransform)healthLabel.transform;
        label.anchorMin = new Vector2(0f, 1f);
        label.anchorMax = new Vector2(1f, 1f);
        label.pivot = new Vector2(0.5f, 0f);
        label.sizeDelta = new Vector2(0f, 30f);
        label.anchoredPosition = new Vector2(0f, 2f);
        healthLabel.fontSize = 20f;
    }

    static Canvas FindOverlayCanvas()
    {
        Canvas best = null;
        foreach (Canvas canvas in FindObjectsByType<Canvas>())
        {
            if (!canvas.isRootCanvas || canvas.renderMode != RenderMode.ScreenSpaceOverlay) continue;
            if (!best || canvas.name.Contains("Overlay")) best = canvas;
        }
        return best;
    }

    static TMP_Text MakeText(RectTransform parent, string name, float height, float size)
    {
        GameObject textObject = new GameObject(name, typeof(RectTransform));
        RectTransform rect = (RectTransform)textObject.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(0.1f, height);
        rect.anchorMax = new Vector2(0.9f, height);
        rect.sizeDelta = new Vector2(0f, size * 2f);

        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        text.alignment = TextAlignmentOptions.Center;
        text.fontSize = size;
        text.fontStyle = FontStyles.Bold;
        text.color = Color.white;
        text.raycastTarget = false;
        text.outlineWidth = 0.2f;
        text.outlineColor = new Color32(0, 0, 0, 200);
        return text;
    }

    public void Show(string promptText, string hintText)
    {
        Set(prompt, promptText);
        Set(hint, hintText);
    }

    // The health of the vehicle the player is in; null hides the bar.
    public void ShowHealth(Vehicle vehicle)
    {
        if (!healthBar) return;
        bool show = vehicle && !vehicle.IsDestroyed;
        if (healthBar.activeSelf != show) healthBar.SetActive(show);
        if (!show)
        {
            shownHealth = -1f;
            return;
        }

        float health = vehicle.HealthFraction;
        if (shownHealth >= 0f && health < shownHealth - 0.0001f) flashUntil = Time.time + 0.15f;
        shownHealth = health;
        healthFill.anchorMax = new Vector2(Mathf.Max(0.001f, health), 1f);
        healthFill.offsetMax = new Vector2(-3f, -3f);
        Color color = health > 0.5f ? Color.Lerp(new Color(1f, 0.85f, 0.2f), new Color(0.35f, 0.9f, 0.4f), (health - 0.5f) * 2f)
                                    : Color.Lerp(new Color(0.95f, 0.2f, 0.15f), new Color(1f, 0.85f, 0.2f), health * 2f);
        if (Time.time < flashUntil) color = Color.white;
        healthFillImage.color = color;
        string label = vehicle.DisplayName.ToUpperInvariant();
        if (healthLabel.text != label) healthLabel.text = label;
    }

    static void Set(TMP_Text text, string value)
    {
        if (!text) return;
        bool show = !string.IsNullOrEmpty(value);
        if (text.gameObject.activeSelf != show) text.gameObject.SetActive(show);
        if (show && text.text != value) text.text = value;
    }
}
