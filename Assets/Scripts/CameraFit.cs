using UnityEngine;

// Giữ nguyên bề ngang mà camera nhìn thấy khi màn hình hẹp hơn khung hình lúc dựng màn.
// Màn chơi được dựng ở khung khoảng 2,1:1; trên 16:9 nếu không lùi camera thì nhân vật ở mép
// trái và điểm sinh quái ở mép phải bị cắt mất. Màn hình rộng hơn thì giữ nguyên, chỉ thấy thêm hai bên.
[RequireComponent(typeof(Camera))]
public class CameraFit : MonoBehaviour
{
    [Tooltip("Tỉ lệ rộng / cao của khung hình lúc dựng màn.")]
    public float designAspect = 2.1f;

    [Tooltip("Không lùi quá mức này, để không nhìn thấy ra ngoài mép trên của hình nền.")]
    public float maxSize = 5.9f;

    private Camera cam;
    private float designSize;
    private float lastAspect = -1f;

    void Awake()
    {
        cam = GetComponent<Camera>();
        designSize = cam.orthographicSize;
        Apply();
    }

    void LateUpdate()
    {
        // Người chơi có thể đổi kích thước cửa sổ giữa chừng.
        if (!Mathf.Approximately(cam.aspect, lastAspect)) Apply();
    }

    private void Apply()
    {
        lastAspect = cam.aspect;
        if (!cam.orthographic || lastAspect <= 0f) return;

        cam.orthographicSize = (lastAspect < designAspect)
            ? Mathf.Min(designSize * designAspect / lastAspect, Mathf.Max(maxSize, designSize))
            : designSize;
    }
}
