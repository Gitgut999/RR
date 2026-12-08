using UnityEngine;

// Cài đặt dùng chung giữa các màn, lưu bằng PlayerPrefs.
public static class GameSettings
{
    public const int MinAudioOffsetMs = -200;
    public const int MaxAudioOffsetMs = 200;

    private const string AudioOffsetKey = "AudioOffsetMs";

    private static bool loaded;
    private static int audioOffsetMs;

    // Số dương: người chơi nghe nhạc trễ hơn hình, nên note được dời đến muộn hơn chừng đó ms.
    public static int AudioOffsetMs
    {
        get
        {
            if (!loaded)
            {
                audioOffsetMs = Mathf.Clamp(PlayerPrefs.GetInt(AudioOffsetKey, 0), MinAudioOffsetMs, MaxAudioOffsetMs);
                loaded = true;
            }
            return audioOffsetMs;
        }
        set
        {
            audioOffsetMs = Mathf.Clamp(value, MinAudioOffsetMs, MaxAudioOffsetMs);
            loaded = true;
            PlayerPrefs.SetInt(AudioOffsetKey, audioOffsetMs);
        }
    }

    #region Phím bấm
    private static readonly KeyCode[] DefaultKeys = { KeyCode.UpArrow, KeyCode.DownArrow, KeyCode.Space, KeyCode.F };
    private static KeyCode[] keys;

    public static KeyCode Key(GameAction action)
    {
        LoadKeys();
        return keys[(int)action];
    }

    // Phím nào dùng được để gán: bàn phím thôi, trừ Esc (đã dành cho tạm dừng).
    public static bool IsBindable(KeyCode key)
    {
        return key != KeyCode.None && key != KeyCode.Escape && key < KeyCode.Mouse0;
    }

    // Gán phím cho một hành động. Nếu phím đó đang thuộc hành động khác thì hai hành động đổi phím cho nhau,
    // để không bao giờ có hai hành động trùng phím.
    public static void SetKey(GameAction action, KeyCode key)
    {
        if (!IsBindable(key)) return;
        LoadKeys();

        int index = (int)action;
        for (int i = 0; i < keys.Length; i++)
        {
            if (i != index && keys[i] == key) keys[i] = keys[index];
        }
        keys[index] = key;
        SaveKeys();
    }

    public static void ResetKeys()
    {
        keys = (KeyCode[])DefaultKeys.Clone();
        SaveKeys();
    }

    // Tên phím hiển thị cho người chơi.
    public static string KeyName(KeyCode key)
    {
        switch (key)
        {
            case KeyCode.UpArrow: return "Lên";
            case KeyCode.DownArrow: return "Xuống";
            case KeyCode.LeftArrow: return "Trái";
            case KeyCode.RightArrow: return "Phải";
            case KeyCode.Return: return "Enter";
            case KeyCode.KeypadEnter: return "Enter (số)";
            case KeyCode.LeftShift: return "Shift trái";
            case KeyCode.RightShift: return "Shift phải";
            case KeyCode.LeftControl: return "Ctrl trái";
            case KeyCode.RightControl: return "Ctrl phải";
            case KeyCode.LeftAlt: return "Alt trái";
            case KeyCode.RightAlt: return "Alt phải";
        }

        string name = key.ToString();
        if (name.StartsWith("Alpha")) return name.Substring(5);
        if (name.StartsWith("Keypad")) return name.Substring(6) + " (số)";
        return name;
    }

    private static string PrefKey(int index) { return "Key_" + (GameAction)index; }

    private static void LoadKeys()
    {
        if (keys != null) return;

        keys = new KeyCode[DefaultKeys.Length];
        bool valid = true;
        for (int i = 0; i < keys.Length; i++)
        {
            keys[i] = (KeyCode)PlayerPrefs.GetInt(PrefKey(i), (int)DefaultKeys[i]);
            if (!System.Enum.IsDefined(typeof(KeyCode), keys[i]) || !IsBindable(keys[i])) valid = false;
            for (int j = 0; j < i; j++) if (keys[j] == keys[i]) valid = false;
        }

        // Dữ liệu lưu hỏng hoặc trùng phím: quay về mặc định.
        if (!valid) keys = (KeyCode[])DefaultKeys.Clone();
    }

    private static void SaveKeys()
    {
        for (int i = 0; i < keys.Length; i++) PlayerPrefs.SetInt(PrefKey(i), (int)keys[i]);
        PlayerPrefs.Save();
    }
    #endregion
}

// Các hành động trong màn chơi mà người chơi có thể tự gán phím.
public enum GameAction { Top, Bottom, Slow, Filter }
