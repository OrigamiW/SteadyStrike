using TMPro;
using UnityEngine;

public class CopingCoachPromptManager : MonoBehaviour
{
    [Header("UI")]
    public TMP_Text promptText;
    public CanvasGroup promptCanvasGroup;

    [Header("Trigger Thresholds")]
    [Range(0f, 1f)] public float highArousalThreshold = 0.72f;
    [Range(0f, 1f)] public float recoveryThreshold = 0.48f;
    [Range(0f, 1f)] public float lowArousalThreshold = 0.28f;
    [Range(0f, 1f)] public float negativeValenceThreshold = 0.45f;
    public float staleAffectTimeout = 2.0f;
    public float trendThreshold = 0.03f;

    [Header("Timing")]
    public float holdSeconds = 2.8f;
    public float fadeSpeed = 4f;
    public float minPromptGap = 13.0f;
    public bool suppressDuringResetWindow = true;

    [Header("Logging")]
    public bool logSuppressionChanges = true;
    public bool logCooldownBlockedCandidates = true;
    public float blockedCandidateLogGap = 4.0f;

    [Header("Debug")]
    public bool enableForcePromptKey = true;
    public KeyCode forcePromptKey = KeyCode.P;

    private float visibleUntil = -1f;
    private float nextAllowedPromptTime = 0f;
    private bool promptVisible = false;
    private bool wasHighArousal = false;
    private float lastArousal = 0f;
    private string lastLoggedSuppression = "init";
    private float lastBlockedCandidateLogTime = -999f;

    public bool IsPromptVisible { get { return promptVisible; } }
    public int PromptCount { get; private set; }
    public float LastPromptShownTime { get; private set; } = -1f;
    public float NextAllowedPromptTime { get { return nextAllowedPromptTime; } }
    public float NextPromptAllowedIn { get { return Mathf.Max(0f, nextAllowedPromptTime - Time.unscaledTime); } }
    public string LastPromptId { get; private set; } = "none";
    public string LastPromptMessage { get; private set; } = "";
    public string LastPromptPhase { get; private set; } = "none";
    public float LastPromptArousal { get; private set; } = -1f;
    public float LastPromptValence { get; private set; } = -1f;
    public string LastTrend { get; private set; } = "stable";
    public bool PromptManagerEligible { get; private set; }
    public bool PromptCandidateActive { get; private set; }
    public string CurrentCandidateId { get; private set; } = "none";
    public string LastSuppressionReason { get; private set; } = "not_evaluated";

    private readonly string[] actionCuePrompts =
    {
        "Long exhale. One target at a time.",
        "Steady first. Then act.",
        "Loosen your shoulders and refocus on the next target."
    };

    private readonly string[] reappraisalPrompts =
    {
        "This activation can help you focus—use it, do not fight it.",
        "Your body is preparing for the challenge. Stay steady and act.",
        "Treat the pressure as energy for the next move."
    };

    private readonly string[] groundingPrompts =
    {
        "You are still in control. Exhale slowly and re-center.",
        "Notice the tension, then narrow your focus to the next action.",
        "Control the pace. Do not rush the next shot."
    };

    private readonly string[] recoveryPrompts =
    {
        "Good—control is returning. Keep this rhythm.",
        "That is better. Maintain the slower exhale.",
        "Stay with this pace and keep your focus narrow."
    };

    private void Start()
    {
        minPromptGap = 13.0f;   // Pilot cooldown in seconds.
        lastArousal = Mathf.Clamp01(AffectState.Arousal);
        HideNow();

        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "coach_prompt_config",
                "enabled=" + (ConditionManager.Instance != null && ConditionManager.Instance.CoachEnabled ? 1 : 0),
                "high=" + highArousalThreshold.ToString("F2") +
                ";recovery=" + recoveryThreshold.ToString("F2") +
                ";low=" + lowArousalThreshold.ToString("F2") +
                ";negValence=" + negativeValenceThreshold.ToString("F2") +
                ";minGap=" + minPromptGap.ToString("F2") +
                ";hold=" + holdSeconds.ToString("F2") +
                ";suppressReset=" + (suppressDuringResetWindow ? 1 : 0)
            );
        }
    }

    private void Update()
    {
        if (enableForcePromptKey && Input.GetKeyDown(forcePromptKey))
        {
            ShowPrompt(
                "manual_test",
                "Long exhale. One target at a time.",
                "manual",
                Mathf.Clamp01(AffectState.Arousal),
                Mathf.Clamp01(AffectState.Valence),
                true
            );
        }

        string reason;
        if (!ShouldRunCoach(out reason))
        {
            PromptManagerEligible = false;
            PromptCandidateActive = false;
            CurrentCandidateId = "none";
            LastSuppressionReason = reason;
            MaybeLogSuppression(reason);

            HideWithFadeOrImmediate();
            lastArousal = Mathf.Clamp01(AffectState.Arousal);
            return;
        }

        PromptManagerEligible = true;
        LastSuppressionReason = "none";
        MaybeLogSuppression("none");

        EvaluateTrigger();
        UpdateVisibility();
    }

    private bool ShouldRunCoach(out string reason)
    {
        if (promptText == null)
        {
            reason = "missing_prompt_text";
            return false;
        }

        if (ConditionManager.Instance == null)
        {
            reason = "missing_condition_manager";
            return false;
        }

        if (!ConditionManager.Instance.CoachEnabled)
        {
            reason = "coach_disabled_for_condition";
            return false;
        }

        if (GameManager.Instance != null && !GameManager.Instance.IsRunning)
        {
            reason = "game_not_running";
            return false;
        }

        if (Time.time - AffectState.LastReceiveTime > staleAffectTimeout)
        {
            reason = "stale_affect";
            return false;
        }

        if (suppressDuringResetWindow && GameManager.Instance != null && GameManager.Instance.IsInResetWindow)
        {
            reason = "reset_window";
            return false;
        }

        reason = "none";
        return true;
    }

    private string GetTrend(float currentArousal)
    {
        float delta = currentArousal - lastArousal;
        if (delta >= trendThreshold) return "rising";
        if (delta <= -trendThreshold) return "falling";
        return "stable";
    }

    private void EvaluateTrigger()
    {
        float a = Mathf.Clamp01(AffectState.Arousal);
        float v = Mathf.Clamp01(AffectState.Valence);
        string trend = GetTrend(a);
        LastTrend = trend;

        bool high = a >= highArousalThreshold;
        bool recovering = wasHighArousal && a <= recoveryThreshold;
        bool low = a <= lowArousalThreshold;
        bool finalRush = GameManager.Instance != null && GameManager.Instance.IsFinalRush;

        if (high)
        {
            wasHighArousal = true;
        }

        string candidateId = DetermineCandidateId(high, recovering, low, finalRush, trend, v);
        PromptCandidateActive = candidateId != "none";
        CurrentCandidateId = candidateId;

        if (!PromptCandidateActive)
        {
            lastArousal = a;
            return;
        }

        if (Time.unscaledTime < nextAllowedPromptTime)
        {
            LastSuppressionReason = "cooldown";
            MaybeLogBlockedCandidate(candidateId, trend, a, v);

            if (recovering)
            {
                wasHighArousal = false;
            }

            lastArousal = a;
            return;
        }

        string message = ResolvePromptMessage(candidateId);
        ShowPrompt(candidateId, message, trend, a, v, false);

        if (recovering)
        {
            wasHighArousal = false;
        }

        lastArousal = a;
    }

    private string DetermineCandidateId(bool high, bool recovering, bool low, bool finalRush, string trend, float valence)
    {
        if (high)
        {
            if (trend == "rising" || finalRush)
                return "high_action";

            if (valence <= negativeValenceThreshold)
                return "high_grounding";

            return "high_reappraisal";
        }

        if (recovering)
            return "recovery";

        if (low && finalRush)
            return "low_focus";

        return "none";
    }

    private string ResolvePromptMessage(string promptId)
    {
        switch (promptId)
        {
            case "high_action":
                return PickFromArray(actionCuePrompts);
            case "high_grounding":
                return PickFromArray(groundingPrompts);
            case "high_reappraisal":
                return PickFromArray(reappraisalPrompts);
            case "recovery":
                return PickFromArray(recoveryPrompts);
            case "low_focus":
                return "Stay engaged—steady pace, next target.";
            default:
                return "Long exhale. One target at a time.";
        }
    }

    private void UpdateVisibility()
    {
        if (!promptVisible) return;

        if (Time.unscaledTime <= visibleUntil)
        {
            SetCanvasAlpha(1f);
            return;
        }

        if (promptCanvasGroup != null)
        {
            promptCanvasGroup.alpha = Mathf.MoveTowards(promptCanvasGroup.alpha, 0f, fadeSpeed * Time.unscaledDeltaTime);
            if (promptCanvasGroup.alpha <= 0.01f)
            {
                HideNow();
            }
        }
        else
        {
            HideNow();
        }
    }

    private void ShowPrompt(string promptId, string message, string trend, float arousal, float valence, bool manual)
    {
        if (promptText == null) return;

        promptText.text = message;
        promptText.gameObject.SetActive(true);

        if (promptCanvasGroup != null)
        {
            promptCanvasGroup.alpha = 1f;
            promptCanvasGroup.gameObject.SetActive(true);
        }

        promptVisible = true;
        visibleUntil = Time.unscaledTime + holdSeconds;
        nextAllowedPromptTime = Time.unscaledTime + minPromptGap;

        PromptCount++;
        LastPromptShownTime = Time.unscaledTime;
        LastPromptId = promptId;
        LastPromptMessage = message;
        LastPromptPhase = GameManager.Instance != null ? GameManager.Instance.CurrentSupportPhase : "unknown";
        LastPromptArousal = arousal;
        LastPromptValence = valence;
        LastSuppressionReason = "none";

        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "coach_prompt_show",
                promptId,
                "promptCount=" + PromptCount +
                ";trend=" + trend +
                ";arousal=" + arousal.ToString("F3") +
                ";valence=" + valence.ToString("F3") +
                ";phase=" + LastPromptPhase +
                ";manual=" + (manual ? 1 : 0) +
                ";holdSeconds=" + holdSeconds.ToString("F2") +
                ";nextAllowedIn=" + minPromptGap.ToString("F2") +
                ";msg=" + message
            );
        }
    }

    public void HideNow()
    {
        promptVisible = false;
        visibleUntil = -1f;

        if (promptText != null)
        {
            promptText.text = "";
            promptText.gameObject.SetActive(false);
        }

        if (promptCanvasGroup != null)
        {
            promptCanvasGroup.alpha = 0f;
            promptCanvasGroup.gameObject.SetActive(false);
        }
    }

    private void HideWithFadeOrImmediate()
    {
        if (!promptVisible) return;

        if (promptCanvasGroup == null)
        {
            HideNow();
        }
        else
        {
            promptCanvasGroup.alpha = Mathf.MoveTowards(promptCanvasGroup.alpha, 0f, fadeSpeed * Time.unscaledDeltaTime);
            if (promptCanvasGroup.alpha <= 0.01f)
            {
                HideNow();
            }
        }
    }

    private void SetCanvasAlpha(float a)
    {
        if (promptCanvasGroup != null)
        {
            promptCanvasGroup.alpha = a;
        }
    }

    private string PickFromArray(string[] arr)
    {
        if (arr == null || arr.Length == 0) return "Long exhale. One target at a time.";
        return arr[Random.Range(0, arr.Length)];
    }

    private void MaybeLogSuppression(string reason)
    {
        if (!logSuppressionChanges) return;
        if (reason == lastLoggedSuppression) return;

        lastLoggedSuppression = reason;

        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "coach_prompt_suppression_state",
                reason,
                "managerEligible=" + (PromptManagerEligible ? 1 : 0) +
                ";candidate=" + CurrentCandidateId +
                ";visible=" + (promptVisible ? 1 : 0) +
                ";age=" + AffectState.UdpAgeUnscaled.ToString("F3")
            );
        }
    }

    private void MaybeLogBlockedCandidate(string candidateId, string trend, float arousal, float valence)
    {
        if (!logCooldownBlockedCandidates) return;
        if (Time.unscaledTime - lastBlockedCandidateLogTime < blockedCandidateLogGap) return;

        lastBlockedCandidateLogTime = Time.unscaledTime;

        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "coach_prompt_candidate_blocked",
                candidateId,
                "reason=cooldown" +
                ";nextAllowedIn=" + NextPromptAllowedIn.ToString("F3") +
                ";trend=" + trend +
                ";arousal=" + arousal.ToString("F3") +
                ";valence=" + valence.ToString("F3") +
                ";phase=" + (GameManager.Instance != null ? GameManager.Instance.CurrentSupportPhase : "unknown")
            );
        }
    }
}
