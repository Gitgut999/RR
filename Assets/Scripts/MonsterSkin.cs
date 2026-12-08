using UnityEngine;

// Thay hình một con quái (đang mượn prefab quái sẵn có) bằng bộ khung hình khác và tự chạy hoạt ảnh.
// Giữ nguyên chiều cao trên màn hình của con quái gốc để vùng đánh và cảm giác khoảng cách không đổi.
public class MonsterSkin : MonoBehaviour
{
    private const float FramesPerSecond = 10f;

    private SpriteRenderer spriteRenderer;
    private Sprite[] fly;
    private Sprite[] dizzy;
    private bool isDizzy;
    private float clock;

    // sizeFactor: chiều cao so với con quái gốc (1 = bằng). Hình mới quay mặt sang phải nên được lật lại.
    public static MonsterSkin Apply(GameObject monster, Sprite[] flyFrames, Sprite[] dizzyFrames, float sizeFactor)
    {
        if (monster == null || flyFrames == null || flyFrames.Length == 0 || flyFrames[0] == null) return null;

        SpriteRenderer target = monster.GetComponentInChildren<SpriteRenderer>(true);
        if (target == null) return null;

        float oldHeight = (target.sprite != null) ? target.sprite.bounds.size.y : 1f;
        float newHeight = Mathf.Max(0.01f, flyFrames[0].bounds.size.y);

        // Hoạt ảnh của prefab gốc sẽ ghi đè sprite mỗi frame nên phải tắt.
        foreach (Animator animator in monster.GetComponentsInChildren<Animator>(true)) animator.enabled = false;

        // Quái bay từ phải sang trái nên phải nhìn về bên trái.
        bool mirrored = target.transform.lossyScale.x < 0f;
        target.sprite = flyFrames[0];
        target.flipX = !mirrored;
        target.color = Color.white;

        monster.transform.localScale *= oldHeight / newHeight * sizeFactor;

        MonsterSkin skin = monster.AddComponent<MonsterSkin>();
        skin.spriteRenderer = target;
        skin.fly = flyFrames;
        skin.dizzy = dizzyFrames;
        // Lệch pha ngẫu nhiên để cả đàn không vỗ cánh đều tăm tắp.
        skin.clock = Random.value;
        return skin;
    }

    // Bị đánh văng: chuyển sang hình choáng (nếu bộ hình có).
    public void Dizzy()
    {
        if (dizzy == null || dizzy.Length == 0 || dizzy[0] == null) return;
        isDizzy = true;
        clock = 0f;
    }

    void Update()
    {
        if (spriteRenderer == null) return;

        clock += Time.deltaTime;
        Sprite[] frames = isDizzy ? dizzy : fly;

        // Chạy xuôi rồi ngược (1-2-3-4-3-2) cho cánh vỗ mượt thay vì giật về khung đầu.
        int count = frames.Length;
        int index = 0;
        if (count > 1)
        {
            int cycle = (count > 2) ? count * 2 - 2 : count;
            int step = Mathf.FloorToInt(clock * FramesPerSecond) % cycle;
            index = (step < count) ? step : cycle - step;
        }
        if (frames[index] != null) spriteRenderer.sprite = frames[index];
    }
}
