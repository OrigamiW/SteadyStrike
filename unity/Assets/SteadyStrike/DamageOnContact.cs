using UnityEngine;

public class DamageOnContact : MonoBehaviour
{
    public float damagePerSecond = 20f;
    public string playerTag = "Player";

    [Header("Time Pressure Damage Ramp")]
    public bool rampDamageWithTimePressure = true;
    public float endDamageMultiplier = 1.35f;

    private void OnTriggerStay(Collider other)
    {
        if (GameManager.Instance != null && !GameManager.Instance.IsRunning) return;
        if (!other.CompareTag(playerTag)) return;

        var ph = other.GetComponent<PlayerHealth>();
        if (ph == null) return;

        float dps = damagePerSecond;

        if (rampDamageWithTimePressure && GameManager.Instance != null)
        {
            float tp = GameManager.Instance.TimePressure01;
            dps *= Mathf.Lerp(1f, endDamageMultiplier, tp);
        }

        ph.TakeDamage(dps * Time.deltaTime);
    }
}
