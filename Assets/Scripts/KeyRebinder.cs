using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Điều khiển các nút gán phím trong bảng Cài đặt: bấm một nút rồi bấm phím muốn dùng.
// Esc để huỷ. Phím đang thuộc hành động khác thì hai hành động đổi phím cho nhau.
public class KeyRebinder : MonoBehaviour
{
    private static readonly Color IdleColor = Color.white;
    private static KeyCode[] allKeys;

    // Gọi sau mỗi lần phím thay đổi, để nơi khác (dòng hướng dẫn ở menu) cập nhật theo.
    public System.Action onChanged;

    // Bật cho bảng đổi phím mở trong lúc tạm dừng: Esc đóng bảng này thay vì bỏ tạm dừng.
    public bool closeOnEscape;

    // Đang có bảng đổi phím "ăn" phím Esc (đang chờ phím, đang mở kiểu closeOnEscape, hoặc vừa xử lý Esc trong frame này):
    // nơi khác (bảng tạm dừng) phải bỏ qua Esc.
    public static bool CapturesEscape
    {
        get { return listeningOwner != null || escapeOwner != null || escapeFrame == Time.frameCount; }
    }

    private static KeyRebinder listeningOwner;
    private static KeyRebinder escapeOwner;
    private static int escapeFrame = -1;

    private readonly List<GameAction> actions = new List<GameAction>();
    private readonly List<Button> buttons = new List<Button>();
    private int listening = -1;

    public void Add(GameAction action, Button button)
    {
        int index = actions.Count;
        actions.Add(action);
        buttons.Add(button);
        button.onClick.AddListener(() => StartListening(index));
        Refresh();
    }

    public void ResetToDefault()
    {
        listening = -1;
        GameSettings.ResetKeys();
        Refresh();
        onChanged?.Invoke();
    }

    private void StartListening(int index)
    {
        // Bỏ chọn nút, nếu không Space / Enter vừa gán sẽ bị hệ thống UI hiểu là "bấm nút" lần nữa.
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        listening = (listening == index) ? -1 : index;
        Refresh();
    }

    void OnEnable()
    {
        if (closeOnEscape) escapeOwner = this;
    }

    void Update()
    {
        if (listening < 0)
        {
            if (closeOnEscape && Input.GetKeyDown(KeyCode.Escape))
            {
                escapeFrame = Time.frameCount;
                gameObject.SetActive(false);
            }
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape))
        {
            escapeFrame = Time.frameCount;
            listening = -1;
            Refresh();
            return;
        }

        if (!Input.anyKeyDown) return;

        if (allKeys == null) allKeys = (KeyCode[])System.Enum.GetValues(typeof(KeyCode));
        foreach (KeyCode key in allKeys)
        {
            if (!GameSettings.IsBindable(key) || !Input.GetKeyDown(key)) continue;

            GameSettings.SetKey(actions[listening], key);
            UISound.Assign();
            listening = -1;
            Refresh();
            onChanged?.Invoke();
            return;
        }
    }

    void OnDisable()
    {
        listening = -1;
        if (escapeOwner == this) escapeOwner = null;
        Refresh();
    }

    private void Refresh()
    {
        if (listening >= 0) listeningOwner = this;
        else if (listeningOwner == this) listeningOwner = null;

        for (int i = 0; i < buttons.Count; i++)
        {
            if (buttons[i] == null) continue;
            bool waiting = (i == listening);
            if (buttons[i].targetGraphic != null) buttons[i].targetGraphic.color = waiting ? UIKit.Yellow : IdleColor;

            TMPro.TMP_Text label = buttons[i].GetComponentInChildren<TMPro.TMP_Text>(true);
            if (label == null) continue;
            label.text = waiting ? "Bấm phím" : GameSettings.KeyName(GameSettings.Key(actions[i]));
            // Tên phím dài (ví dụ "Shift phải") tự thu nhỏ cho vừa ô.
            label.enableAutoSizing = true;
            label.fontSizeMin = 8f;
            label.fontSizeMax = 12f;
        }
    }
}
