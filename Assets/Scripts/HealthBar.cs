using UnityEngine;
using UnityEngine.UI;

public class HealthBar : MonoBehaviour
{
    public static HealthBar instance;

    [Header("UI Thanh Máu")]
    public Image healthBarFill;

    void Awake()
    {
       
        instance = this; 
    }

    
    public void UpdateHealth(int currentMiss, int maxMiss)
    {
        if (healthBarFill != null)
        {
            healthBarFill.fillAmount = (float)(maxMiss - currentMiss) / maxMiss;
        }
    }
}