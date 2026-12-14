using UnityEngine;

public class AffectDirector : MonoBehaviour
{
    public Light keyLight;
    public Camera cam;

    [Header("Target Zone")]
    [Range(0f, 1f)] public float targetArousal = 0.55f;

    [Header("Fog")]
    public float neutralFog = 0.006f;
    public float highSupportFog = 0.0015f;
    public float lowActivationFog = 0.008f;

    [Header("Light")]
    public float neutralLightIntensity = 1.0f;
    public float highSupportLightIntensity = 1.25f;
    public float lowActivationLightIntensity = 0.95f;
    public Color neutralColor = new Color(0.82f, 0.88f, 1.0f);
    public Color highSupportColor = new Color(0.68f, 0.82f, 1.0f);
    public Color lowActivationColor = new Color(1.0f, 0.72f, 0.55f);

    [Header("Camera")]
    public float neutralFov = 60f;
    public float highSupportFov = 58f;
    public float lowActivationFov = 64f;

    [Header("Shake")]
    public float maxShake = 0.0025f;
    public float shakeFreq = 2f;
    public float shakeSmooth = 20f;

    private Vector3 camLocalStart;
    private Vector3 camLocalVel;

    public float LastSupportT { get; private set; }
    public float LastActivationT { get; private set; }
    public float LastFogDensity { get; private set; }
    public float LastLightIntensity { get; private set; }
    public float LastCameraFov { get; private set; }
    public float LastShakeMagnitude { get; private set; }
    public string VisualMode { get; private set; } = "neutral";

    private void Start()
    {
        RenderSettings.fog = true;
        if (cam == null) cam = Camera.main;
        if (cam != null) camLocalStart = cam.transform.localPosition;

        LastFogDensity = RenderSettings.fogDensity;
        LastLightIntensity = keyLight != null ? keyLight.intensity : -1f;
        LastCameraFov = cam != null ? cam.fieldOfView : -1f;
        LastShakeMagnitude = 0f;
    }

    private void Update()
    {
        float a = Mathf.Clamp01(AffectState.Arousal);
        float supportT = 0f;
        float activationT = 0f;

        if (a > targetArousal)
        {
            supportT = Mathf.InverseLerp(targetArousal, 1f, a);
            supportT = Mathf.SmoothStep(0f, 1f, supportT);
        }
        else if (a < targetArousal)
        {
            activationT = Mathf.InverseLerp(targetArousal, 0f, a);
            activationT = Mathf.SmoothStep(0f, 1f, activationT);
        }

        LastSupportT = supportT;
        LastActivationT = activationT;

        if (supportT > 0f)
        {
            RenderSettings.fogDensity = Mathf.Lerp(neutralFog, highSupportFog, supportT);
            VisualMode = "high_arousal_support";
        }
        else if (activationT > 0f)
        {
            RenderSettings.fogDensity = Mathf.Lerp(neutralFog, lowActivationFog, activationT);
            VisualMode = "low_arousal_activation";
        }
        else
        {
            RenderSettings.fogDensity = neutralFog;
            VisualMode = "target_zone_neutral";
        }

        LastFogDensity = RenderSettings.fogDensity;

        if (keyLight != null)
        {
            if (supportT > 0f)
            {
                keyLight.intensity = Mathf.Lerp(neutralLightIntensity, highSupportLightIntensity, supportT);
                keyLight.color = Color.Lerp(neutralColor, highSupportColor, supportT);
            }
            else if (activationT > 0f)
            {
                keyLight.intensity = Mathf.Lerp(neutralLightIntensity, lowActivationLightIntensity, activationT);
                keyLight.color = Color.Lerp(neutralColor, lowActivationColor, activationT);
            }
            else
            {
                keyLight.intensity = neutralLightIntensity;
                keyLight.color = neutralColor;
            }

            LastLightIntensity = keyLight.intensity;
        }
        else
        {
            LastLightIntensity = -1f;
        }

        if (cam != null)
        {
            if (supportT > 0f)
            {
                cam.fieldOfView = Mathf.Lerp(neutralFov, highSupportFov, supportT);
            }
            else if (activationT > 0f)
            {
                cam.fieldOfView = Mathf.Lerp(neutralFov, lowActivationFov, activationT);
            }
            else
            {
                cam.fieldOfView = neutralFov;
            }

            LastCameraFov = cam.fieldOfView;
        }
        else
        {
            LastCameraFov = -1f;
        }
    }

    private void LateUpdate()
    {
        if (cam == null) return;

        float a = Mathf.Clamp01(AffectState.Arousal);
        float supportT = a > targetArousal
            ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(targetArousal, 1f, a))
            : 0f;

        float activationT = a < targetArousal
            ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(targetArousal, 0f, a))
            : 0f;

        float appliedShake = 0f;
        if (activationT > 0f)
        {
            appliedShake = Mathf.Lerp(0f, maxShake, activationT * 0.35f);
        }

        LastShakeMagnitude = appliedShake;

        if (supportT > 0f || appliedShake <= 0.0001f)
        {
            cam.transform.localPosition = Vector3.SmoothDamp(
                cam.transform.localPosition,
                camLocalStart,
                ref camLocalVel,
                1f / Mathf.Max(1f, shakeSmooth)
            );
            return;
        }

        float tt = Time.time * shakeFreq;
        float nx = Mathf.PerlinNoise(tt, 0f) - 0.5f;
        float nz = Mathf.PerlinNoise(0f, tt) - 0.5f;
        Vector3 target = camLocalStart + new Vector3(nx, 0f, nz) * appliedShake;

        cam.transform.localPosition = Vector3.SmoothDamp(
            cam.transform.localPosition,
            target,
            ref camLocalVel,
            1f / Mathf.Max(1f, shakeSmooth)
        );
    }
}
