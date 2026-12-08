using UnityEngine;

// Bộ hình của các con quái thêm vào sau (không có prefab riêng): game mượn prefab quái sẵn có
// rồi thay hình bằng các khung ở đây. Nằm ở Assets/Resources/MonsterSkins.asset.
[CreateAssetMenu(menuName = "Rhythm/Monster Skin Library", fileName = "MonsterSkins")]
public class MonsterSkinLibrary : ScriptableObject
{
    [Header("Bọ đỏ: quái thường")]
    public Sprite[] bugFly;
    [Tooltip("Hình choáng váng, hiện khi bị đánh văng.")]
    public Sprite[] bugDizzy;

    [Header("Rồng xanh: quái giữ, quái to và boss")]
    public Sprite[] dragonFly;

    [Header("Rồng cam: boss (để trống thì boss dùng rồng xanh)")]
    public Sprite[] bossFly;

    private static MonsterSkinLibrary cached;
    private static bool looked;

    public static MonsterSkinLibrary Instance
    {
        get
        {
            if (!looked || (cached == null && !Application.isPlaying))
            {
                looked = true;
                cached = Resources.Load<MonsterSkinLibrary>("MonsterSkins");
            }
            return cached;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset()
    {
        looked = false;
        cached = null;
    }

    public bool HasBug => bugFly != null && bugFly.Length > 0 && bugFly[0] != null;
    public bool HasDragon => dragonFly != null && dragonFly.Length > 0 && dragonFly[0] != null;
    public bool HasBoss => bossFly != null && bossFly.Length > 0 && bossFly[0] != null;
}
