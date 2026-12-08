using UnityEngine;
using UnityEngine.EventSystems;

// Phản hồi cho nút: phóng to nhẹ khi rê chuột, lún xuống khi bấm, tuỳ chọn "thở" để gây chú ý.
// Dùng thời gian không phụ thuộc Time.timeScale nên vẫn chạy khi game tạm dừng.
public class ButtonFeel : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
{
    public float hoverScale = 1.07f;
    public float pressScale = 0.94f;
    public float speed = 16f;

    [Tooltip("Biên độ phóng to thu nhỏ liên tục khi không rê chuột (0 = tắt).")]
    public float pulse = 0f;

    [Tooltip("Bật cho nút mà hành động của nó đã tự phát tiếng riêng (ví dụ nút CHƠI).")]
    public bool silentClick;

    private Vector3 baseScale;
    private float current = 1f;
    private bool hovered;
    private bool pressed;

    void Awake()
    {
        baseScale = transform.localScale;
    }

    void OnDisable()
    {
        hovered = pressed = false;
        current = 1f;
        transform.localScale = baseScale;
    }

    void Update()
    {
        float target = pressed ? pressScale : (hovered ? hoverScale : 1f);
        if (!pressed && !hovered && pulse > 0f)
        {
            target = 1f + pulse * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3.2f));
        }

        current = Mathf.Lerp(current, target, 1f - Mathf.Exp(-speed * Mathf.Min(Time.unscaledDeltaTime, 0.05f)));
        transform.localScale = baseScale * current;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        hovered = true;
        if (Usable) UISound.Hover();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left && Usable && !silentClick) UISound.Click();
    }

    private bool Usable
    {
        get { return !TryGetComponent(out UnityEngine.UI.Selectable selectable) || selectable.IsInteractable(); }
    }

    public void OnPointerExit(PointerEventData eventData) { hovered = false; pressed = false; }
    public void OnPointerDown(PointerEventData eventData) { pressed = true; }
    public void OnPointerUp(PointerEventData eventData) { pressed = false; }
}
