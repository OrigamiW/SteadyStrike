using UnityEngine;

public class EnemyHealth : MonoBehaviour
{
    [Header("Health")]
    public float maxHP = 100f;
    public Transform hpBarFill;

    [Header("Death")]
    public float destroyDelay = 0f;

    private float currentHP;
    private Vector3 hpBarFillStartScale;
    private bool isDead = false;

    void Awake()
    {
        currentHP = maxHP;

        if (hpBarFill != null)
        {
            hpBarFillStartScale = hpBarFill.localScale;
        }
    }

    void Start()
    {
        UpdateHpBar();
    }

    public void TakeDamage(float amount)
    {
        if (isDead) return;
        if (GameManager.Instance != null && !GameManager.Instance.IsRunning) return;

        currentHP -= amount;

        if (currentHP <= 0f)
        {
            currentHP = 0f;
            UpdateHpBar();
            Die();
            return;
        }

        UpdateHpBar();
    }

    void UpdateHpBar()
    {
        if (hpBarFill == null) return;

        float t = Mathf.Clamp01(currentHP / maxHP);
        Vector3 s = hpBarFillStartScale;
        s.x = hpBarFillStartScale.x * t;
        hpBarFill.localScale = s;
    }

    void Die()
    {
        if (isDead) return;
        isDead = true;

        // Record the kill before removing the object.
        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent("enemy_killed", gameObject.name);
        }

        if (GameManager.Instance != null)
        {
            GameManager.Instance.RegisterKill();
        }

        if (destroyDelay > 0f)
        {
            Destroy(gameObject, destroyDelay);
        }
        else
        {
            Destroy(gameObject);
        }
    }
}
