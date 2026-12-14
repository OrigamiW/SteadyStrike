using System;
using TMPro;
using UnityEngine;

public enum StudyCondition
{
    Baseline = 0,
    BiofeedbackOnly = 1,
    BiofeedbackPlusCoach = 2
}

public class ConditionManager : MonoBehaviour
{
    public static ConditionManager Instance { get; private set; }

    [Header("Current Condition")]
    [SerializeField] private StudyCondition currentCondition = StudyCondition.Baseline;

    [Header("Scene References")]
    public UdpAffectReceiver udpReceiver;
    public StressSpawner stressSpawner;
    public AffectDirector affectDirector;
    public CopingCoachPromptManager coachPromptManager;
    public TMP_Text conditionText;

    [Header("Baseline / Fixed Scaffold Defaults")]
    public bool fixedScaffoldEnabled = true;
    public bool forceFogInBaseline = true;
    public float neutralFogDensity = 0f;
    public float neutralVolume = 0.15f;
    public float neutralPitch = 1.0f;
    public float neutralFov = 60f;
    public float neutralLightIntensity = 1.2f;
    public Color neutralLightColor = new Color(0.65f, 0.8f, 1.0f);

    [Header("Debug Hotkeys")]
    public bool enableDebugHotkeys = true;
    public KeyCode baselineKey = KeyCode.Alpha1;
    public KeyCode biofeedbackOnlyKey = KeyCode.Alpha2;
    public KeyCode biofeedbackPlusCoachKey = KeyCode.Alpha3;

    private AudioSource cachedAudio;
    private Camera cachedCam;
    private Light cachedLight;
    private Vector3 camLocalStart;

    public event Action<StudyCondition> OnConditionChanged;

    public StudyCondition CurrentCondition { get { return currentCondition; } }
    public bool FixedScaffoldEnabled { get { return fixedScaffoldEnabled; } }
    public bool AdaptationEnabled { get { return currentCondition != StudyCondition.Baseline; } }
    public bool CoachEnabled { get { return currentCondition == StudyCondition.BiofeedbackPlusCoach; } }

    public string CurrentModeLabel
    {
        get
        {
            switch (currentCondition)
            {
                case StudyCondition.Baseline:
                    return "BaselineFixedScaffold";
                case StudyCondition.BiofeedbackOnly:
                    return "BiofeedbackPersonalizedScaffold";
                case StudyCondition.BiofeedbackPlusCoach:
                    return "BiofeedbackPlusCopingCoach";
                default:
                    return currentCondition.ToString();
            }
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
    }

    private void Reset()
    {
        udpReceiver = FindObjectOfType<UdpAffectReceiver>();
        stressSpawner = FindObjectOfType<StressSpawner>();
        affectDirector = FindObjectOfType<AffectDirector>();
        coachPromptManager = FindObjectOfType<CopingCoachPromptManager>();
    }

    private void Start()
    {
        CacheRefs();
        ApplyCondition(forceLog: true);
    }

    private void Update()
    {
        if (!enableDebugHotkeys) return;

        if (Input.GetKeyDown(baselineKey))
            SetCondition(StudyCondition.Baseline);

        if (Input.GetKeyDown(biofeedbackOnlyKey))
            SetCondition(StudyCondition.BiofeedbackOnly);

        if (Input.GetKeyDown(biofeedbackPlusCoachKey))
            SetCondition(StudyCondition.BiofeedbackPlusCoach);
    }

    private void LateUpdate()
    {
        if (!AdaptationEnabled)
        {
            ForceNeutralOutputs(hardReset: false);
        }
    }

    public void SetCondition(StudyCondition newCondition)
    {
        if (currentCondition == newCondition) return;

        currentCondition = newCondition;
        ApplyCondition(forceLog: true);
    }

    private void CacheRefs()
    {
        if (udpReceiver == null) udpReceiver = FindObjectOfType<UdpAffectReceiver>();
        if (stressSpawner == null) stressSpawner = FindObjectOfType<StressSpawner>();
        if (affectDirector == null) affectDirector = FindObjectOfType<AffectDirector>();
        if (coachPromptManager == null) coachPromptManager = FindObjectOfType<CopingCoachPromptManager>();

        if (udpReceiver != null)
        {
            cachedAudio = udpReceiver.audioSource;
        }

        if (affectDirector != null)
        {
            cachedCam = affectDirector.cam != null ? affectDirector.cam : Camera.main;
            cachedLight = affectDirector.keyLight;
        }
        else
        {
            cachedCam = Camera.main;
        }

        if (cachedCam != null)
        {
            camLocalStart = cachedCam.transform.localPosition;
        }
    }

    private void ApplyCondition(bool forceLog)
    {
        CacheRefs();

        if (stressSpawner != null)
        {
            stressSpawner.adaptiveMode = AdaptationEnabled;
        }

        if (affectDirector != null)
        {
            affectDirector.enabled = AdaptationEnabled;
        }

        if (!CoachEnabled && coachPromptManager != null)
        {
            coachPromptManager.HideNow();
        }

        if (!AdaptationEnabled)
        {
            ForceNeutralOutputs(hardReset: true);
        }

        if (GameManager.Instance != null)
        {
            GameManager.Instance.NotifyConditionChanged(currentCondition);
        }

        UpdateConditionText();
        OnConditionChanged?.Invoke(currentCondition);

        if (forceLog && SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "condition_applied",
                CurrentModeLabel,
                "condition=" + currentCondition +
                ";adaptation=" + (AdaptationEnabled ? 1 : 0) +
                ";coach=" + (CoachEnabled ? 1 : 0) +
                ";stressSpawnerAdaptive=" + (stressSpawner != null && stressSpawner.adaptiveMode ? 1 : 0) +
                ";affectDirectorEnabled=" + (affectDirector != null && affectDirector.enabled ? 1 : 0) +
                ";promptManagerPresent=" + (coachPromptManager != null ? 1 : 0)
            );
        }
    }

    private void ForceNeutralOutputs(bool hardReset)
    {
        if (forceFogInBaseline)
        {
            RenderSettings.fog = true;
        }

        RenderSettings.fogDensity = neutralFogDensity;

        if (cachedAudio != null)
        {
            cachedAudio.volume = neutralVolume;
            cachedAudio.pitch = neutralPitch;
        }

        if (cachedCam != null)
        {
            cachedCam.fieldOfView = neutralFov;

            if (hardReset)
            {
                cachedCam.transform.localPosition = camLocalStart;
            }
            else
            {
                cachedCam.transform.localPosition = Vector3.Lerp(
                    cachedCam.transform.localPosition,
                    camLocalStart,
                    Time.unscaledDeltaTime * 15f
                );
            }
        }

        if (cachedLight != null)
        {
            cachedLight.intensity = neutralLightIntensity;
            cachedLight.color = neutralLightColor;
        }
    }

    private void UpdateConditionText()
    {
        if (conditionText == null) return;

        string currentLabel;
        switch (currentCondition)
        {
            case StudyCondition.Baseline:
                currentLabel = "Baseline";
                break;
            case StudyCondition.BiofeedbackOnly:
                currentLabel = "Biofeedback";
                break;
            case StudyCondition.BiofeedbackPlusCoach:
                currentLabel = "Bio+Coach";
                break;
            default:
                currentLabel = currentCondition.ToString();
                break;
        }

        conditionText.text =
            "Condition: " + currentLabel + "\n" +
            "[1] Baseline\n" +
            "[2] Biofeedback\n" +
            "[3] Bio+Coach";
    }
}
