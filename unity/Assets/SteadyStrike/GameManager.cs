using UnityEngine;
using TMPro;
using UnityEngine.SceneManagement;

public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    private const int OfficialTargetKills = 50;
    private const float OfficialRoundDuration = 90f;
    private const float OfficialFinalRushStart = 72f;
    private const float OfficialFinalRushThreshold = OfficialRoundDuration - OfficialFinalRushStart; // remaining time <= 18s
    private const float OfficialResetWindowDuration = 3f;
    private static readonly float[] OfficialFixedResetTimes = new float[] { 27f, 54f };

    [Header("Pilot Task Preset (forced at runtime for the study)")]
    [Tooltip("The pilot task preset overrides Inspector values in Awake and Start.")]
    public bool usePilotTaskPreset = true;
    public int presetTargetKills = OfficialTargetKills;
    public float presetRoundDuration = OfficialRoundDuration;
    [Tooltip("Remaining-time threshold. 18 means final rush starts at elapsed time 72 in a 90-second round.")]
    public float presetFinalRushThreshold = OfficialFinalRushThreshold;
    public bool presetEnableFixedResetWindows = true;
    public float[] presetFixedResetTimes = new float[] { 27f, 54f };
    public float presetResetWindowDuration = OfficialResetWindowDuration;

    [TextArea(2, 4)]
    public string presetIntroInstruction =
        "90 seconds. Reach 50 kills under pressure.\nLong exhale. Stay steady. One target at a time.";

    [TextArea(2, 4)]
    public string presetResetWindowInstruction =
        "Reset window: slow exhale, relax shoulders, re-focus on one target.";

    [Header("Win Condition")]
    public int targetKills = 10;
    public TMP_Text killCountText;

    [Header("Pressure Round")]
    public float roundDuration = 60f;
    public float finalRushThreshold = 15f;
    public TMP_Text timerText;
    public TMP_Text objectiveText;
    public TMP_Text statusText;
    public float introStatusSeconds = 4f;

    [Header("Fixed Self-Regulation Scaffold")]
    public bool enableFixedResetWindows = true;
    public float[] fixedResetTimes = new float[] { 20f, 40f };
    public float resetWindowDuration = 3f;

    [TextArea(2, 4)]
    public string introInstruction =
        "Steady performance under pressure. Long exhale. One target at a time.";

    [TextArea(2, 4)]
    public string resetWindowInstruction =
        "Reset window: slow exhale, relax shoulders, re-focus on one target.";

    public TMP_Text performanceText;

    [Header("Optional Player Reference")]
    public PlayerHealth playerHealth;

    [Header("Game Over UI")]
    public GameObject gameOverPanel;
    public TMP_Text gameOverText;

    [Header("Optional: Hide UI On End")]
    public GameObject[] hideOnEnd;

    [Header("Optional: Disable These On End")]
    public MonoBehaviour[] disableOnEnd;

    [Header("Restart Settings")]
    public float restartDelay = 1.0f;

    private int kills = 0;
    private int shotsFired = 0;
    private float damageTaken = 0f;
    private float lastObservedHP = -1f;
    private StudyCondition cachedCondition = StudyCondition.Baseline;

    public bool IsRunning { get; private set; } = true;

    private float endTime = -999f;
    private float remainingTime;
    private bool finalRushTriggered = false;
    private int activeResetIndex = -1;

    public int CurrentKills { get { return kills; } }
    public int TargetKills { get { return targetKills; } }
    public int ShotsFired { get { return shotsFired; } }
    public float DamageTaken { get { return damageTaken; } }
    public float RemainingTime { get { return remainingTime; } }
    public float ElapsedTime { get { return Mathf.Clamp(roundDuration - remainingTime, 0f, roundDuration); } }
    public float CurrentPlayerHP { get { return playerHealth != null ? playerHealth.currentHP : -1f; } }
    public bool IsInResetWindow { get { return activeResetIndex >= 0; } }
    public int ActiveResetIndex { get { return activeResetIndex; } }
    public bool FinalRushTriggered { get { return finalRushTriggered; } }
    public string CurrentSupportPhase { get { return IsInResetWindow ? "reset_window" : (IsFinalRush ? "final_rush" : "main_task"); } }

    public float TimePressure01
    {
        get
        {
            float safeDuration = Mathf.Max(1f, roundDuration);
            return Mathf.Clamp01(1f - remainingTime / safeDuration);
        }
    }

    public bool IsFinalRush { get { return remainingTime <= finalRushThreshold; } }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        ApplyPilotTaskPreset();
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        // Keep the Inspector aligned with the official pilot envelope during editing.
        if (!Application.isPlaying)
        {
            usePilotTaskPreset = true;
            presetTargetKills = OfficialTargetKills;
            presetRoundDuration = OfficialRoundDuration;
            presetFinalRushThreshold = OfficialFinalRushThreshold;
            presetEnableFixedResetWindows = true;
            presetFixedResetTimes = (float[])OfficialFixedResetTimes.Clone();
            presetResetWindowDuration = OfficialResetWindowDuration;

            targetKills = OfficialTargetKills;
            roundDuration = OfficialRoundDuration;
            finalRushThreshold = OfficialFinalRushThreshold;
            enableFixedResetWindows = true;
            fixedResetTimes = (float[])OfficialFixedResetTimes.Clone();
            resetWindowDuration = OfficialResetWindowDuration;
        }
    }
#endif

    private void ApplyPilotTaskPreset()
    {
        // All study conditions use the same round duration and reset windows.
        usePilotTaskPreset = true;

        presetTargetKills = OfficialTargetKills;
        presetRoundDuration = OfficialRoundDuration;
        presetFinalRushThreshold = OfficialFinalRushThreshold;
        presetEnableFixedResetWindows = true;
        presetFixedResetTimes = (float[])OfficialFixedResetTimes.Clone();
        presetResetWindowDuration = OfficialResetWindowDuration;

        targetKills = OfficialTargetKills;
        roundDuration = OfficialRoundDuration;
        finalRushThreshold = OfficialFinalRushThreshold;

        enableFixedResetWindows = true;
        resetWindowDuration = OfficialResetWindowDuration;
        fixedResetTimes = (float[])OfficialFixedResetTimes.Clone();

        introInstruction = presetIntroInstruction;
        resetWindowInstruction = presetResetWindowInstruction;
    }

    private void Start()
    {
        ApplyPilotTaskPreset();

        if (playerHealth == null) playerHealth = FindObjectOfType<PlayerHealth>();

        kills = 0;
        shotsFired = 0;
        damageTaken = 0f;
        remainingTime = roundDuration;
        IsRunning = true;
        finalRushTriggered = false;
        activeResetIndex = -1;
        cachedCondition = ConditionManager.Instance != null
            ? ConditionManager.Instance.CurrentCondition
            : StudyCondition.Baseline;
        lastObservedHP = playerHealth != null ? playerHealth.currentHP : -1f;

        UpdateKillUI();
        UpdateTimerUI();
        UpdateObjectiveUI();
        UpdatePerformanceUI();
        UpdateStatusUI();

        if (gameOverPanel != null) gameOverPanel.SetActive(false);

        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "game_start",
                "targetKills=" + targetKills,
                "roundDuration=" + roundDuration.ToString("F1") +
                ";condition=" + cachedCondition +
                ";preset=" + (usePilotTaskPreset ? 1 : 0) +
                ";finalRushThreshold=" + finalRushThreshold.ToString("F1") +
                ";finalRushStart=" + (roundDuration - finalRushThreshold).ToString("F1") +
                ";resetTimes=" + ResetTimesToString() +
                ";resetDuration=" + resetWindowDuration.ToString("F1")
            );
        }
    }

    public void NotifyConditionChanged(StudyCondition newCondition)
    {
        cachedCondition = newCondition;
        UpdateStatusUI();
    }

    public void RegisterKill()
    {
        if (!IsRunning) return;

        kills++;
        UpdateKillUI();
        UpdateObjectiveUI();
        UpdatePerformanceUI();

        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "kill_registered",
                kills.ToString(),
                "targetKills=" + targetKills +
                ";elapsed=" + ElapsedTime.ToString("F2") +
                ";timeLeft=" + remainingTime.ToString("F1") +
                ";hp=" + CurrentPlayerHP.ToString("F1") +
                ";shots=" + shotsFired +
                ";phase=" + CurrentSupportPhase
            );
        }

        if (kills >= targetKills)
        {
            Win();
        }
    }

    public void Lose(string reason)
    {
        if (!IsRunning) return;

        IsRunning = false;
        endTime = Time.unscaledTime;

        if (gameOverPanel != null) gameOverPanel.SetActive(true);
        if (gameOverText != null)
        {
            int remainingKills = Mathf.Max(0, targetKills - kills);

            gameOverText.text =
                "Game Over - " + reason + "\n" +
                "Kills: " + kills + "/" + targetKills + "\n" +
                "Need: " + remainingKills + " more\n" +
                "HP Remaining: " + Mathf.Max(0f, CurrentPlayerHP).ToString("0") + "\n" +
                "Damage Taken: " + damageTaken.ToString("0");
        }

        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "game_lose",
                reason,
                "kills=" + kills +
                ";targetKills=" + targetKills +
                ";elapsed=" + ElapsedTime.ToString("F2") +
                ";timeLeft=" + remainingTime.ToString("F1") +
                ";hp=" + CurrentPlayerHP.ToString("F1") +
                ";damageTaken=" + damageTaken.ToString("F1") +
                ";shots=" + shotsFired
            );
        }

        DisableGameplay();
        HideUIOnEnd();

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void Win()
    {
        if (!IsRunning) return;

        IsRunning = false;
        endTime = Time.unscaledTime;

        if (gameOverPanel != null) gameOverPanel.SetActive(true);
        if (gameOverText != null)
        {
            gameOverText.text =
                "You Win!\n" +
                "Kills: " + kills + "/" + targetKills + "\n" +
                "HP Remaining: " + Mathf.Max(0f, CurrentPlayerHP).ToString("0") + "\n" +
                "Damage Taken: " + damageTaken.ToString("0");
        }

        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "game_win",
                "kills=" + kills,
                "targetKills=" + targetKills +
                ";elapsed=" + ElapsedTime.ToString("F2") +
                ";timeLeft=" + remainingTime.ToString("F1") +
                ";hp=" + CurrentPlayerHP.ToString("F1") +
                ";damageTaken=" + damageTaken.ToString("F1") +
                ";shots=" + shotsFired
            );
        }

        DisableGameplay();
        HideUIOnEnd();

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void DisableGameplay()
    {
        if (disableOnEnd == null) return;

        foreach (MonoBehaviour mb in disableOnEnd)
        {
            if (mb != null) mb.enabled = false;
        }
    }

    private void HideUIOnEnd()
    {
        if (hideOnEnd != null)
        {
            foreach (GameObject go in hideOnEnd)
            {
                if (go != null) go.SetActive(false);
            }
        }

        if (statusText != null)
        {
            statusText.text = "";
            statusText.gameObject.SetActive(false);
        }

        if (performanceText != null)
        {
            performanceText.gameObject.SetActive(false);
        }

        if (objectiveText != null)
        {
            objectiveText.gameObject.SetActive(false);
        }

        if (ConditionManager.Instance != null && ConditionManager.Instance.coachPromptManager != null)
        {
            ConditionManager.Instance.coachPromptManager.HideNow();
        }
    }

    private void UpdateKillUI()
    {
        if (killCountText != null)
            killCountText.text = "Kills: " + kills + "/" + targetKills;
    }

    private void UpdateTimerUI()
    {
        if (timerText == null) return;

        float t = Mathf.Max(0f, remainingTime);
        timerText.text = "Time: " + t.ToString("0");
    }

    private void UpdateObjectiveUI()
    {
        if (objectiveText == null) return;

        int remain = Mathf.Max(0, targetKills - kills);
        objectiveText.text =
            "Objective: Reach " + targetKills + " kills within " + roundDuration.ToString("0") + " seconds\n" +
            "Remaining: " + remain;
    }

    private void UpdatePerformanceUI()
    {
        if (performanceText == null) return;

        float hp = CurrentPlayerHP >= 0f ? CurrentPlayerHP : 0f;
        performanceText.text =
            "HP: " + hp.ToString("0") + "\n" +
            "Damage Taken: " + damageTaken.ToString("0") + "\n" +
            "Shots: " + shotsFired;
    }

    private void UpdateStatusUI()
    {
        if (statusText == null) return;

        float elapsed = roundDuration - remainingTime;

        if (elapsed < introStatusSeconds)
        {
            statusText.text =
                "Performance Pressure Trial\n" +
                introInstruction;
            return;
        }

        if (IsInResetWindow)
        {
            statusText.text =
                "Reset Window\n" +
                resetWindowInstruction;
            return;
        }

        if (IsFinalRush)
        {
            statusText.text = "Final Rush\nStay steady. One target at a time.";
            return;
        }

        statusText.text = "";
    }

    private int GetActiveResetIndex(float elapsed)
    {
        if (!enableFixedResetWindows || fixedResetTimes == null || fixedResetTimes.Length == 0)
            return -1;

        for (int i = 0; i < fixedResetTimes.Length; i++)
        {
            float start = fixedResetTimes[i];
            float end = start + resetWindowDuration;
            if (elapsed >= start && elapsed < end)
            {
                return i;
            }
        }

        return -1;
    }

    private void UpdateResetWindowState(float elapsed)
    {
        int newIndex = GetActiveResetIndex(elapsed);

        if (newIndex != activeResetIndex)
        {
            if (activeResetIndex >= 0 && SessionLogger.Instance != null)
            {
                SessionLogger.Instance.LogEvent(
                    "reset_window_end",
                    "index=" + activeResetIndex,
                    "elapsed=" + elapsed.ToString("F2") +
                    ";timeLeft=" + remainingTime.ToString("F1") +
                    ";kills=" + kills
                );
            }

            activeResetIndex = newIndex;

            if (activeResetIndex >= 0 && SessionLogger.Instance != null)
            {
                SessionLogger.Instance.LogEvent(
                    "reset_window_start",
                    "index=" + activeResetIndex,
                    "elapsed=" + elapsed.ToString("F2") +
                    ";timeLeft=" + remainingTime.ToString("F1") +
                    ";instruction=" + resetWindowInstruction
                );
            }
        }
    }

    private void UpdateDamageTracking()
    {
        if (playerHealth == null) return;

        if (lastObservedHP < 0f)
        {
            lastObservedHP = playerHealth.currentHP;
            return;
        }

        if (playerHealth.currentHP < lastObservedHP)
        {
            float delta = lastObservedHP - playerHealth.currentHP;
            damageTaken += delta;

            if (SessionLogger.Instance != null)
            {
                SessionLogger.Instance.LogEvent(
                    "player_damage_taken",
                    "damage=" + delta.ToString("F1"),
                    "hp=" + playerHealth.currentHP.ToString("F1") +
                    ";totalDamage=" + damageTaken.ToString("F1") +
                    ";phase=" + CurrentSupportPhase
                );
            }
        }

        lastObservedHP = playerHealth.currentHP;
    }

    private void Update()
    {
        if (IsRunning)
        {
            if (Input.GetMouseButtonDown(0))
            {
                shotsFired++;
                UpdatePerformanceUI();
            }

            remainingTime -= Time.unscaledDeltaTime;
            if (remainingTime < 0f) remainingTime = 0f;

            float elapsed = roundDuration - remainingTime;
            UpdateResetWindowState(elapsed);
            UpdateDamageTracking();
            UpdateTimerUI();
            UpdateStatusUI();
            UpdatePerformanceUI();

            if (!finalRushTriggered && IsFinalRush)
            {
                finalRushTriggered = true;

                if (SessionLogger.Instance != null)
                {
                    SessionLogger.Instance.LogEvent(
                        "final_rush_start",
                        "timeLeft=" + remainingTime.ToString("F1"),
                        "elapsed=" + elapsed.ToString("F2") +
                        ";kills=" + kills +
                        ";targetKills=" + targetKills
                    );
                }
            }

            if (remainingTime <= 0f)
            {
                if (kills >= targetKills) Win();
                else Lose("Time up");
            }

            return;
        }

        if (Time.unscaledTime - endTime < restartDelay) return;

        if (Input.GetMouseButtonDown(0))
        {
            if (SessionLogger.Instance != null)
            {
                SessionLogger.Instance.LogEvent("restart_clicked", "kills=" + kills);
            }

            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }
    }

    private string ResetTimesToString()
    {
        if (fixedResetTimes == null || fixedResetTimes.Length == 0) return "none";

        string s = "";
        for (int i = 0; i < fixedResetTimes.Length; i++)
        {
            if (i > 0) s += "|";
            s += fixedResetTimes[i].ToString("F1");
        }
        return s;
    }
}
