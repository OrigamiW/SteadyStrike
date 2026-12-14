using System;
using System.IO;
using System.Text;
using System.Globalization;
using TMPro;
using UnityEngine;

public class SessionLogger : MonoBehaviour
{
    public static SessionLogger Instance { get; private set; }

    [Header("Session Info")]
    public bool autoStartLogging = true;
    public string participantId = "demo";
    public string sessionTag = "session";

    [Tooltip("Record the within-subject order, e.g., ABC, ACB, BAC, BCA, CAB, CBA. This is critical for later order-effect analysis.")]
    public string conditionOrder = "ABC";

    [Tooltip("0, 1, 2... within the participant's condition order. Set this in the Inspector for each round if you run one condition per scene/session.")]
    public int conditionBlockIndex = 0;

    [Header("Sampling")]
    public float sampleInterval = 0.2f;
    public bool logWhileGameStopped = true;

    [Header("Optional References")]
    public UdpAffectReceiver udpReceiver;
    public AffectDirector affectDirector;
    public StressSpawner stressSpawner;
    public CopingCoachPromptManager coachPromptManager;

    [Header("Optional UI")]
    public TMP_Text loggerStatusText;

    private const string SchemaVersion = "support_log_v3_coach";

    private StreamWriter writer;
    private string currentFilePath;
    private float nextSampleTime = 0f;
    private int rowsSinceFlush = 0;
    private float lastLoggedArousal = 0f;

    private bool cachedIsRunning = true;
    private StudyCondition cachedCondition = StudyCondition.Baseline;

    public string CurrentFilePath { get { return currentFilePath; } }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private void Start()
    {
        CacheRefs();

        if (autoStartLogging)
        {
            StartLogging();
        }

        cachedIsRunning = GameManager.Instance == null || GameManager.Instance.IsRunning;
        cachedCondition = ConditionManager.Instance != null
            ? ConditionManager.Instance.CurrentCondition
            : StudyCondition.Baseline;
        lastLoggedArousal = Mathf.Clamp01(AffectState.Arousal);
    }

    private void Update()
    {
        if (writer == null) return;

        CacheRefs();

        bool isRunningNow = GameManager.Instance == null || GameManager.Instance.IsRunning;
        if (isRunningNow != cachedIsRunning)
        {
            cachedIsRunning = isRunningNow;
            LogEvent("game_running_changed", isRunningNow ? "running" : "stopped");
        }

        if (ConditionManager.Instance != null && ConditionManager.Instance.CurrentCondition != cachedCondition)
        {
            cachedCondition = ConditionManager.Instance.CurrentCondition;
            LogEvent(
                "condition_changed_detected",
                ConditionManager.Instance.CurrentModeLabel,
                "condition=" + ConditionManager.Instance.CurrentCondition +
                ";adaptation=" + (ConditionManager.Instance.AdaptationEnabled ? 1 : 0) +
                ";coach=" + (ConditionManager.Instance.CoachEnabled ? 1 : 0)
            );
        }

        if (Time.unscaledTime >= nextSampleTime)
        {
            nextSampleTime = Time.unscaledTime + sampleInterval;

            if (logWhileGameStopped || isRunningNow)
            {
                LogSample();
            }
        }

        UpdateStatusText();
    }

    private void OnDestroy()
    {
        StopLogging();
    }

    private void OnApplicationQuit()
    {
        StopLogging();
    }

    public void StartLogging()
    {
        if (writer != null) return;

        CacheRefs();

        string dir = Application.persistentDataPath;
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string ts = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        string fileName = sessionTag + "_" + participantId + "_" + ts + ".csv";
        currentFilePath = Path.Combine(dir, fileName);

        writer = new StreamWriter(currentFilePath, false, Encoding.UTF8);
        writer.WriteLine(HeaderLine());
        writer.Flush();

        nextSampleTime = Time.unscaledTime;
        rowsSinceFlush = 0;
        lastLoggedArousal = Mathf.Clamp01(AffectState.Arousal);

        LogEvent(
            "session_start",
            participantId,
            "sessionTag=" + sessionTag +
            ";conditionOrder=" + conditionOrder +
            ";blockIndex=" + conditionBlockIndex +
            ";schema=" + SchemaVersion
        );

        LogEvent(
            "logger_config",
            "sampleInterval=" + F(sampleInterval),
            "logWhileGameStopped=" + (logWhileGameStopped ? 1 : 0)
        );
    }

    public void StopLogging()
    {
        if (writer == null) return;

        LogEvent("session_end", participantId, "rowsSinceFlush=" + rowsSinceFlush);
        writer.Flush();
        writer.Close();
        writer = null;
    }

    public void LogEvent(string eventType, string detail = "", string extra = "")
    {
        if (writer == null) return;

        WriteRow(
            rowType: "event",
            eventType: eventType,
            detail: detail,
            extra: extra
        );
    }

    private void LogSample()
    {
        WriteRow(
            rowType: "sample",
            eventType: "",
            detail: "",
            extra: ""
        );
    }

    private string HeaderLine()
    {
        return string.Join(",", new string[]
        {
            "schema_version",
            "wall_time_iso",
            "time_unscaled",
            "frame",
            "row_type",
            "participant_id",
            "session_tag",
            "condition",
            "condition_order",
            "condition_block_index",
            "support_mode",
            "adaptation_enabled",
            "coach_enabled",
            "seq",
            "packets_received",
            "udp_age_unscaled",
            "python_send_ms",
            "signal_ready",
            "arousal_raw",
            "arousal",
            "valence",
            "conf",
            "last_receive_time",
            "last_receive_unscaled",
            "arousal_zone",
            "affect_trend",
            "phase",
            "is_reset_window",
            "reset_index",
            "is_final_rush",
            "is_running",
            "elapsed_time",
            "remaining_time",
            "time_pressure",
            "current_kills",
            "target_kills",
            "shots_fired",
            "damage_taken",
            "player_hp",
            "visual_mode",
            "visual_support_t",
            "visual_activation_t",
            "fog_density",
            "light_intensity",
            "camera_fov",
            "shake_magnitude",
            "audio_mode",
            "audio_volume",
            "audio_pitch",
            "audio_target_volume",
            "audio_target_pitch",
            "spawn_adaptive",
            "spawn_zone",
            "last_spawn_interval",
            "last_spawn_base_interval",
            "last_spawn_speed",
            "last_spawn_speed_multiplier",
            "last_spawn_time_pressure",
            "spawn_count",
            "coach_prompt_visible",
            "coach_prompt_count",
            "coach_prompt_manager_eligible",
            "coach_prompt_candidate_active",
            "coach_prompt_candidate_id",
            "coach_prompt_suppression",
            "next_prompt_allowed_in",
            "last_prompt_id",
            "last_prompt_phase",
            "event_type",
            "detail",
            "extra"
        });
    }

    private string GetArousalZone(float arousal)
    {
        if (arousal >= 0.72f) return "high";
        if (arousal <= 0.35f) return "low";
        return "target";
    }

    private string GetTrend(float currentArousal)
    {
        float delta = currentArousal - lastLoggedArousal;
        if (delta >= 0.03f) return "rising";
        if (delta <= -0.03f) return "falling";
        return "stable";
    }

    private void WriteRow(string rowType, string eventType, string detail, string extra)
    {
        if (writer == null) return;

        CacheRefs();

        ConditionManager cm = ConditionManager.Instance;
        GameManager gm = GameManager.Instance;

        string condition = cm != null ? cm.CurrentCondition.ToString() : "Unknown";
        string supportMode = cm != null ? cm.CurrentModeLabel : "Unknown";
        bool adaptationEnabled = cm != null && cm.AdaptationEnabled;
        bool coachEnabled = cm != null && cm.CoachEnabled;

        bool isRunning = gm == null || gm.IsRunning;
        float arousal = Mathf.Clamp01(AffectState.Arousal);
        string arousalZone = GetArousalZone(arousal);
        string affectTrend = GetTrend(arousal);

        string phase = gm != null ? gm.CurrentSupportPhase : "unknown";
        bool isResetWindow = gm != null && gm.IsInResetWindow;
        int resetIndex = gm != null ? gm.ActiveResetIndex : -1;
        bool isFinalRush = gm != null && gm.IsFinalRush;
        float elapsedTime = gm != null ? gm.ElapsedTime : -1f;
        float remainingTime = gm != null ? gm.RemainingTime : -1f;
        float timePressure = gm != null ? gm.TimePressure01 : -1f;
        int currentKills = gm != null ? gm.CurrentKills : 0;
        int targetKills = gm != null ? gm.TargetKills : 0;
        int shotsFired = gm != null ? gm.ShotsFired : 0;
        float damageTaken = gm != null ? gm.DamageTaken : 0f;
        float playerHp = gm != null ? gm.CurrentPlayerHP : -1f;

        string visualMode = "none";
        float visualSupportT = 0f;
        float visualActivationT = 0f;
        float fogDensity = RenderSettings.fogDensity;
        float lightIntensity = -1f;
        float cameraFov = -1f;
        float shakeMagnitude = 0f;

        if (affectDirector != null)
        {
            if (adaptationEnabled)
            {
                visualMode = affectDirector.VisualMode;
                visualSupportT = affectDirector.LastSupportT;
                visualActivationT = affectDirector.LastActivationT;
                shakeMagnitude = affectDirector.LastShakeMagnitude;
            }
            else
            {
                visualMode = "baseline_neutral";
                visualSupportT = 0f;
                visualActivationT = 0f;
                shakeMagnitude = 0f;
            }

            lightIntensity = affectDirector.keyLight != null ? affectDirector.keyLight.intensity : affectDirector.LastLightIntensity;
            cameraFov = affectDirector.cam != null ? affectDirector.cam.fieldOfView : affectDirector.LastCameraFov;
        }
        else
        {
            Camera mainCam = Camera.main;
            if (mainCam != null) cameraFov = mainCam.fieldOfView;
        }

        string audioMode = udpReceiver != null ? udpReceiver.AudioMode : "none";
        float audioVolume = udpReceiver != null ? udpReceiver.CurrentVolume : -1f;
        float audioPitch = udpReceiver != null ? udpReceiver.CurrentPitch : -1f;
        float audioTargetVolume = udpReceiver != null ? udpReceiver.TargetVolume : -1f;
        float audioTargetPitch = udpReceiver != null ? udpReceiver.TargetPitch : -1f;

        bool spawnAdaptive = stressSpawner != null && stressSpawner.LastAdaptiveMode;
        string spawnZone = stressSpawner != null ? stressSpawner.LastSpawnZone : "none";
        float lastSpawnInterval = stressSpawner != null ? stressSpawner.LastSpawnInterval : -1f;
        float lastSpawnBaseInterval = stressSpawner != null ? stressSpawner.LastBaseInterval : -1f;
        float lastSpawnSpeed = stressSpawner != null ? stressSpawner.LastAppliedSpeed : -1f;
        float lastSpawnSpeedMultiplier = stressSpawner != null ? stressSpawner.LastSpeedMultiplier : -1f;
        float lastSpawnTimePressure = stressSpawner != null ? stressSpawner.LastTimePressure : -1f;
        int spawnCount = stressSpawner != null ? stressSpawner.SpawnCount : 0;

        bool promptVisible = coachPromptManager != null && coachPromptManager.IsPromptVisible;
        int promptCount = coachPromptManager != null ? coachPromptManager.PromptCount : 0;
        bool promptManagerEligible = coachPromptManager != null && coachPromptManager.PromptManagerEligible;
        bool promptCandidateActive = coachPromptManager != null && coachPromptManager.PromptCandidateActive;
        string promptCandidateId = coachPromptManager != null ? coachPromptManager.CurrentCandidateId : "none";
        string promptSuppression = coachPromptManager != null ? coachPromptManager.LastSuppressionReason : "none";
        float nextPromptAllowedIn = coachPromptManager != null ? coachPromptManager.NextPromptAllowedIn : -1f;
        string lastPromptId = coachPromptManager != null ? coachPromptManager.LastPromptId : "none";
        string lastPromptPhase = coachPromptManager != null ? coachPromptManager.LastPromptPhase : "none";

        string[] cells = new string[]
        {
            SchemaVersion,
            DateTime.Now.ToString("o", CultureInfo.InvariantCulture),
            F(Time.unscaledTime),
            Time.frameCount.ToString(CultureInfo.InvariantCulture),
            rowType,
            participantId,
            sessionTag,
            condition,
            conditionOrder,
            conditionBlockIndex.ToString(CultureInfo.InvariantCulture),
            supportMode,
            B(adaptationEnabled),
            B(coachEnabled),
            AffectState.Seq.ToString(CultureInfo.InvariantCulture),
            AffectState.PacketsReceived.ToString(CultureInfo.InvariantCulture),
            F(AffectState.UdpAgeUnscaled),
            AffectState.PythonSendMs.ToString(CultureInfo.InvariantCulture),
            AffectState.Ready.ToString(CultureInfo.InvariantCulture),
            F(AffectState.ArousalRaw),
            F(AffectState.Arousal),
            F(AffectState.Valence),
            F(AffectState.Conf),
            F(AffectState.LastReceiveTime),
            F(AffectState.LastReceiveUnscaledTime),
            arousalZone,
            affectTrend,
            phase,
            B(isResetWindow),
            resetIndex.ToString(CultureInfo.InvariantCulture),
            B(isFinalRush),
            B(isRunning),
            F(elapsedTime),
            F(remainingTime),
            F(timePressure),
            currentKills.ToString(CultureInfo.InvariantCulture),
            targetKills.ToString(CultureInfo.InvariantCulture),
            shotsFired.ToString(CultureInfo.InvariantCulture),
            F(damageTaken),
            F(playerHp),
            visualMode,
            F(visualSupportT),
            F(visualActivationT),
            F(fogDensity),
            F(lightIntensity),
            F(cameraFov),
            F(shakeMagnitude),
            audioMode,
            F(audioVolume),
            F(audioPitch),
            F(audioTargetVolume),
            F(audioTargetPitch),
            B(spawnAdaptive),
            spawnZone,
            F(lastSpawnInterval),
            F(lastSpawnBaseInterval),
            F(lastSpawnSpeed),
            F(lastSpawnSpeedMultiplier),
            F(lastSpawnTimePressure),
            spawnCount.ToString(CultureInfo.InvariantCulture),
            B(promptVisible),
            promptCount.ToString(CultureInfo.InvariantCulture),
            B(promptManagerEligible),
            B(promptCandidateActive),
            promptCandidateId,
            promptSuppression,
            F(nextPromptAllowedIn),
            lastPromptId,
            lastPromptPhase,
            eventType,
            detail,
            extra
        };

        writer.WriteLine(CsvLine(cells));

        lastLoggedArousal = arousal;
        rowsSinceFlush++;
        if (rowsSinceFlush >= 10)
        {
            writer.Flush();
            rowsSinceFlush = 0;
        }
    }

    private void UpdateStatusText()
    {
        if (loggerStatusText == null) return;

        loggerStatusText.text =
            "Logger: " + (writer != null ? "ON" : "OFF") + "\n" +
            "Schema: " + SchemaVersion + "\n" +
            "File: " + (string.IsNullOrEmpty(currentFilePath) ? "N/A" : Path.GetFileName(currentFilePath));
    }

    private void CacheRefs()
    {
        if (udpReceiver == null)
        {
            if (ConditionManager.Instance != null && ConditionManager.Instance.udpReceiver != null)
                udpReceiver = ConditionManager.Instance.udpReceiver;
            else
                udpReceiver = FindObjectOfType<UdpAffectReceiver>();
        }

        if (affectDirector == null)
        {
            if (ConditionManager.Instance != null && ConditionManager.Instance.affectDirector != null)
                affectDirector = ConditionManager.Instance.affectDirector;
            else
                affectDirector = FindObjectOfType<AffectDirector>();
        }

        if (stressSpawner == null)
        {
            if (ConditionManager.Instance != null && ConditionManager.Instance.stressSpawner != null)
                stressSpawner = ConditionManager.Instance.stressSpawner;
            else
                stressSpawner = FindObjectOfType<StressSpawner>();
        }

        if (coachPromptManager == null)
        {
            if (ConditionManager.Instance != null && ConditionManager.Instance.coachPromptManager != null)
                coachPromptManager = ConditionManager.Instance.coachPromptManager;
            else
                coachPromptManager = FindObjectOfType<CopingCoachPromptManager>();
        }
    }

    private string CsvLine(string[] cells)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < cells.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(EscapeCsv(cells[i]));
        }
        return sb.ToString();
    }

    private string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";

        bool needQuotes = value.Contains(",") || value.Contains("\"") || value.Contains("\n") || value.Contains("\r");
        if (value.Contains("\""))
        {
            value = value.Replace("\"", "\"\"");
        }

        return needQuotes ? "\"" + value + "\"" : value;
    }

    private string F(float value)
    {
        if (float.IsNaN(value) || float.IsInfinity(value)) return "";
        return value.ToString("0.####", CultureInfo.InvariantCulture);
    }

    private string B(bool value)
    {
        return value ? "1" : "0";
    }
}
