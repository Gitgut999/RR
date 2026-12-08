using UnityEngine;

public class LoopBackground2D : MonoBehaviour
{
    public float scrollSpeed = 3f;
    private float imageWidth;

    void Start()
    {
        if (TryGetComponent(out SpriteRenderer sr))
        {
            imageWidth = sr.bounds.size.x;
        }
    }

    void Update()
    {
        if (imageWidth <= 0f) return;

        transform.Translate(Vector3.left * (scrollSpeed * Time.deltaTime));

        if (transform.position.x <= -imageWidth)
        {
            Vector3 pos = transform.position;
            pos.x += imageWidth * 2f;
            transform.position = pos;
        }
    }
}