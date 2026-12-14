using UnityEngine;
using UnityEngine.UI;

public class PlayerHealthUI : MonoBehaviour
{
    public PlayerHealth playerHealth;
    public Slider hpSlider;

    void Start()
    {
        if (playerHealth != null && hpSlider != null)
        {
            hpSlider.maxValue = playerHealth.maxHP;
            hpSlider.value = playerHealth.currentHP;
        }
    }

    void Update()
    {
        if (playerHealth == null || hpSlider == null) return;
        hpSlider.value = playerHealth.currentHP;
    }
}
