using UnityEngine;

public class PlayerHealth : MonoBehaviour
{
    public float maxHP = 100f;
    public float currentHP = 100f;

    [Header("Out of bounds")]
    public float outOfBoundsY = -5f;

    private void Start()
    {
        currentHP = maxHP;
    }

    private void Update()
    {
        if (GameManager.Instance != null && !GameManager.Instance.IsRunning) return;

        if (transform.position.y < outOfBoundsY)
        {
            Die("Fell out of bounds");
        }
    }

    public void TakeDamage(float amount)
    {
        if (GameManager.Instance != null && !GameManager.Instance.IsRunning) return;

        currentHP -= amount;
        if (currentHP <= 0f)
        {
            currentHP = 0f;
            Die("HP depleted");
        }
    }

    private void Die(string reason)
    {
        if (GameManager.Instance != null)
        {
            GameManager.Instance.Lose(reason);
        }
    }
}
