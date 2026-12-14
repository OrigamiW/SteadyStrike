using UnityEngine;

public class StressSpawner : MonoBehaviour
{
    public GameObject prefab;
    public Transform target;

    [Header("Spawn Position")]
    public float radius = 2f;
    public float baseDist = 8f;

    [Header("Spawn Interval")]
    public float minInterval = 0.50f;
    public float maxInterval = 2.00f;
    public float finalRushInterval = 0.45f;

    [Header("Enemy Lifetime")]
    public float lifeTime = 20f;

    [Header("Adaptive Mode")]
    public bool adaptiveMode = true;

    [Header("Round Pressure Ramp")]
    public bool rampWithTimePressure = true;

    [Header("Arousal Zones")]
    [Range(0f, 1f)] public float lowArousalThreshold = 0.35f;
    [Range(0f, 1f)] public float highArousalThreshold = 0.72f;

    [Tooltip("High arousal = give more progress opportunity. Spawn a bit faster.")]
    public float highArousalIntervalMultiplier = 0.78f;

    [Tooltip("Low arousal = reduce target abundance slightly, so re-engagement comes more from threat/pacing.")]
    public float lowArousalIntervalMultiplier = 1.10f;

    [Header("Enemy Speed")]
    public float enemySpeedStart = 3.8f;
    public float enemySpeedEnd = 6.5f;

    [Tooltip("High arousal = calmer threat. Enemies move a bit slower.")]
    public float highArousalSpeedMultiplier = 0.88f;

    [Tooltip("Low arousal = more activation. Enemies move a bit faster.")]
    public float lowArousalSpeedMultiplier = 1.10f;

    [Header("Reset Window Support")]
    public float resetWindowExitDelay = 0.25f;

    private float nextSpawnAt = 0f;
    private bool loggedResetPause = false;

    public int SpawnCount { get; private set; }
    public float LastSpawnTime { get; private set; } = -1f;
    public float LastBaseInterval { get; private set; } = -1f;
    public float LastSpawnInterval { get; private set; } = -1f;
    public float LastAppliedSpeed { get; private set; } = -1f;
    public float LastSpeedMultiplier { get; private set; } = 1f;
    public float LastTimePressure { get; private set; } = 0f;
    public float LastArousalAtSpawn { get; private set; } = 0f;
    public string LastSpawnZone { get; private set; } = "none";
    public bool LastAdaptiveMode { get; private set; } = false;

    private void OnEnable()
    {
        nextSpawnAt = Time.unscaledTime + 0.2f;
        loggedResetPause = false;
    }

    private string GetArousalZone(float arousal)
    {
        if (arousal >= highArousalThreshold) return "high";
        if (arousal <= lowArousalThreshold) return "low";
        return "target";
    }

    private void Update()
    {
        if (prefab == null || target == null) return;
        if (GameManager.Instance != null && !GameManager.Instance.IsRunning) return;

        if (GameManager.Instance != null && GameManager.Instance.IsInResetWindow)
        {
            nextSpawnAt = Mathf.Max(nextSpawnAt, Time.unscaledTime + resetWindowExitDelay);

            if (!loggedResetPause && SessionLogger.Instance != null)
            {
                loggedResetPause = true;
                SessionLogger.Instance.LogEvent(
                    "spawn_paused_reset_window",
                    "resetIndex=" + GameManager.Instance.ActiveResetIndex,
                    "nextSpawnDelay=" + resetWindowExitDelay.ToString("F2")
                );
            }

            return;
        }

        loggedResetPause = false;

        float now = Time.unscaledTime;
        if (now < nextSpawnAt) return;

        float arousal = Mathf.Clamp01(AffectState.Arousal);
        float timePressure = 0f;

        if (rampWithTimePressure && GameManager.Instance != null)
        {
            timePressure = GameManager.Instance.TimePressure01;
        }

        float baseInterval = rampWithTimePressure
            ? Mathf.Lerp(maxInterval, finalRushInterval, timePressure)
            : maxInterval;

        string zone = adaptiveMode ? GetArousalZone(arousal) : "fixed_scaffold";
        float interval = baseInterval;
        float speedMultiplier = 1f;

        if (adaptiveMode)
        {
            if (zone == "high")
            {
                interval *= highArousalIntervalMultiplier;
                speedMultiplier = highArousalSpeedMultiplier;
            }
            else if (zone == "low")
            {
                interval *= lowArousalIntervalMultiplier;
                speedMultiplier = lowArousalSpeedMultiplier;
            }
        }

        // The final phase can use intervals below minInterval.
        interval = Mathf.Clamp(interval, 0.12f, maxInterval);
        nextSpawnAt = now + interval;

        Vector2 r = Random.insideUnitCircle * radius;

        Vector3 forward = target.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
        forward.Normalize();

        Vector3 right = target.right;
        right.y = 0f;
        if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
        right.Normalize();

        Vector3 pos = target.position + forward * baseDist + right * r.x + forward * r.y;
        pos.y = 0.5f;

        GameObject go = Instantiate(prefab, pos, Quaternion.identity);

        EnemyChaser chaser = go.GetComponent<EnemyChaser>();
        float appliedSpeed = -1f;

        if (chaser != null)
        {
            float speed = Mathf.Lerp(enemySpeedStart, enemySpeedEnd, timePressure) * speedMultiplier;
            appliedSpeed = Mathf.Max(1f, speed);
            chaser.target = target;
            chaser.moveSpeed = appliedSpeed;
        }

        SpawnCount++;
        LastSpawnTime = now;
        LastBaseInterval = baseInterval;
        LastSpawnInterval = interval;
        LastAppliedSpeed = appliedSpeed;
        LastSpeedMultiplier = speedMultiplier;
        LastTimePressure = timePressure;
        LastArousalAtSpawn = arousal;
        LastSpawnZone = zone;
        LastAdaptiveMode = adaptiveMode;

        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "enemy_spawn",
                zone,
                "spawnCount=" + SpawnCount +
                ";timePressure=" + timePressure.ToString("F3") +
                ";arousal=" + arousal.ToString("F3") +
                ";baseInterval=" + baseInterval.ToString("F3") +
                ";interval=" + interval.ToString("F3") +
                ";speedMultiplier=" + speedMultiplier.ToString("F3") +
                ";speed=" + appliedSpeed.ToString("F3") +
                ";adaptive=" + (adaptiveMode ? 1 : 0) +
                ";pos=" + pos.x.ToString("F2") + "|" + pos.y.ToString("F2") + "|" + pos.z.ToString("F2")
            );
        }

        Destroy(go, lifeTime);
    }
}
