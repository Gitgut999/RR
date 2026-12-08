using UnityEngine;

public class ScrollingSprite : MonoBehaviour
{
    [Header("Cài đặt cuộn nền Sprite")]
    public float scrollSpeed = 0.2f;
    private Material mat;

    void Start()
    {
        if (TryGetComponent(out SpriteRenderer sr))
        {
            mat = sr.material;
        }
    }

    void Update()
    {
        if (mat != null)
        {
            mat.mainTextureOffset += new Vector2(scrollSpeed * Time.deltaTime, 0f);
        }
    }

    void OnDestroy()
    {
        // Giải phóng bản sao Material được tạo tự động để tránh rò rỉ bộ nhớ
        if (mat != null)
        {
            Destroy(mat);
        }
    }
}