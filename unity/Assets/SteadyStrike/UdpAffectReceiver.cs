using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Collections.Concurrent;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class UdpAffectReceiver : MonoBehaviour
{
    public int listenPort = 5005;

    [Header("UI")]
    public TMP_Text debugText;
    public Slider arousalSlider;

    [Header("Audio")]
    public AudioSource audioSource;

    [Header("Neutral / Baseline Audio")]
    public float neutralVolume = 0.15f;
    public float neutralPitch = 1.00f;

    [Header("High-Arousal Support Audio")]
    [Tooltip("When the player is tense, make the audio steadier and less sharp.")]
    public float supportVolume = 0.10f;
    public float supportPitch = 0.95f;

    [Header("Low-Arousal Activation Audio")]
    [Tooltip("When the player is too calm / under-engaged, add urgency and drive.")]
    public float activationVolume = 0.28f;
    public float activationPitch = 1.08f;

    [Header("Audio Mapping Thresholds")]
    [Range(0f, 1f)] public float lowArousalThreshold = 0.35f;
    [Range(0f, 1f)] public float highArousalThreshold = 0.72f;

    [Header("Smoothing")]
    [Range(0.01f, 1f)] public float emaAlpha = 0.2f;
    public float audioLerpSpeed = 8f;

    private float arousalSmoothed = 0f;
    private bool hasInitialArousal = false;

    private float currentVolume = 0f;
    private float currentPitch = 1f;
    private float targetVolume = 0f;
    private float targetPitch = 1f;
    private float audioSupportT = 0f;
    private float audioActivationT = 0f;
    private string audioMode = "neutral";

    private int packetsReceived = 0;
    private int lastSeq = -1;
    private long lastPythonSendMs = -1;
    private int lastReady = -1;

    private UdpClient udp;
    private Thread recvThread;
    private volatile bool running;
    private ConcurrentQueue<StateMsg> queue = new ConcurrentQueue<StateMsg>();

    public float CurrentVolume { get { return currentVolume; } }
    public float CurrentPitch { get { return currentPitch; } }
    public float TargetVolume { get { return targetVolume; } }
    public float TargetPitch { get { return targetPitch; } }
    public float AudioSupportT { get { return audioSupportT; } }
    public float AudioActivationT { get { return audioActivationT; } }
    public string AudioMode { get { return audioMode; } }
    public int PacketsReceived { get { return packetsReceived; } }
    public int LastSeq { get { return lastSeq; } }
    public long LastPythonSendMs { get { return lastPythonSendMs; } }
    public int LastReady { get { return lastReady; } }
    public float UdpAgeUnscaled { get { return AffectState.UdpAgeUnscaled; } }
    public bool HasReceivedPacket { get { return packetsReceived > 0; } }

    [Serializable]
    public class StateMsg
    {
        public int seq;
        public long t_send_ms;
        public float arousal;
        public float valence;
        public float conf;

        // The bridge sends 0 during warm-up and 1 once adaptive scaling is active.
        public int ready = -1;
    }

    private void Start()
    {
        running = true;
        udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, listenPort));
        udp.Client.ReceiveTimeout = 1000;

        recvThread = new Thread(ReceiveLoop) { IsBackground = true };
        recvThread.Start();

        currentVolume = neutralVolume;
        currentPitch = neutralPitch;
        targetVolume = neutralVolume;
        targetPitch = neutralPitch;

        if (audioSource != null)
        {
            audioSource.volume = neutralVolume;
            audioSource.pitch = neutralPitch;
        }

        if (SessionLogger.Instance != null)
        {
            SessionLogger.Instance.LogEvent(
                "udp_receiver_start",
                "listenPort=" + listenPort,
                "emaAlpha=" + emaAlpha.ToString("F3") + ";audioLerpSpeed=" + audioLerpSpeed.ToString("F2")
            );
        }
    }

    private void OnDestroy()
    {
        running = false;
        try { if (udp != null) udp.Close(); } catch { }
        try { if (recvThread != null) recvThread.Join(200); } catch { }
    }

    private void ReceiveLoop()
    {
        IPEndPoint any = new IPEndPoint(IPAddress.Any, 0);

        while (running)
        {
            try
            {
                byte[] data = udp.Receive(ref any);
                string json = Encoding.UTF8.GetString(data);
                StateMsg msg = JsonUtility.FromJson<StateMsg>(json);
                if (msg != null) queue.Enqueue(msg);
            }
            catch (SocketException) { }
            catch (Exception) { }
        }
    }

    private void Update()
    {
        StateMsg last = null;
        while (queue.TryDequeue(out StateMsg m)) last = m;
        if (last == null) return;

        float rawArousal = Mathf.Clamp01(last.arousal);

        // Important for the first few seconds: do not initialize EMA from zero.
        if (!hasInitialArousal)
        {
            arousalSmoothed = rawArousal;
            hasInitialArousal = true;
        }
        else
        {
            arousalSmoothed = emaAlpha * rawArousal + (1f - emaAlpha) * arousalSmoothed;
            arousalSmoothed = Mathf.Clamp01(arousalSmoothed);
        }

        if (arousalSlider != null)
            arousalSlider.value = arousalSmoothed;

        int previousSeq = lastSeq;
        packetsReceived++;
        lastSeq = last.seq;
        lastPythonSendMs = last.t_send_ms;
        lastReady = last.ready;

        AffectState.Seq = last.seq;
        AffectState.PythonSendMs = last.t_send_ms;
        AffectState.Ready = last.ready;
        AffectState.ArousalRaw = rawArousal;
        AffectState.Arousal = arousalSmoothed;
        AffectState.Valence = Mathf.Clamp01(last.valence);
        AffectState.Conf = Mathf.Clamp01(last.conf);
        AffectState.LastReceiveTime = Time.time;
        AffectState.LastReceiveUnscaledTime = Time.unscaledTime;
        AffectState.PacketsReceived = packetsReceived;

        if (SessionLogger.Instance != null)
        {
            if (packetsReceived == 1)
            {
                SessionLogger.Instance.LogEvent(
                    "udp_first_packet",
                    "seq=" + last.seq,
                    "ready=" + last.ready + ";arousal=" + rawArousal.ToString("F3") + ";valence=" + last.valence.ToString("F3") + ";conf=" + last.conf.ToString("F3")
                );
            }
            else if (previousSeq >= 0 && last.seq > previousSeq + 1)
            {
                SessionLogger.Instance.LogEvent(
                    "udp_seq_gap",
                    "previousSeq=" + previousSeq,
                    "currentSeq=" + last.seq + ";missed=" + (last.seq - previousSeq - 1)
                );
            }
        }

        UpdateAudio(arousalSmoothed);
        UpdateDebug(last);
    }

    private void UpdateAudio(float arousal)
    {
        if (audioSource == null) return;

        targetVolume = neutralVolume;
        targetPitch = neutralPitch;
        audioSupportT = 0f;
        audioActivationT = 0f;
        audioMode = "neutral";

        ConditionManager cm = ConditionManager.Instance;
        bool adaptationEnabled = (cm == null) ? true : cm.AdaptationEnabled;

        if (!adaptationEnabled)
        {
            if (cm != null)
            {
                targetVolume = cm.neutralVolume;
                targetPitch = cm.neutralPitch;
            }
            else
            {
                targetVolume = neutralVolume;
                targetPitch = neutralPitch;
            }

            audioMode = "baseline_neutral";

            currentVolume = Mathf.Lerp(currentVolume, targetVolume, Time.unscaledDeltaTime * audioLerpSpeed);
            currentPitch = Mathf.Lerp(currentPitch, targetPitch, Time.unscaledDeltaTime * audioLerpSpeed);

            audioSource.volume = currentVolume;
            audioSource.pitch = currentPitch;
            return;
        }

        if (arousal >= highArousalThreshold)
        {
            audioSupportT = Mathf.InverseLerp(highArousalThreshold, 1f, arousal);
            audioSupportT = Mathf.SmoothStep(0f, 1f, audioSupportT);

            targetVolume = Mathf.Lerp(neutralVolume, supportVolume, audioSupportT);
            targetPitch = Mathf.Lerp(neutralPitch, supportPitch, audioSupportT);
            audioMode = "high_arousal_support";
        }
        else if (arousal <= lowArousalThreshold)
        {
            audioActivationT = Mathf.InverseLerp(lowArousalThreshold, 0f, arousal);
            audioActivationT = Mathf.SmoothStep(0f, 1f, audioActivationT);

            targetVolume = Mathf.Lerp(neutralVolume, activationVolume, audioActivationT);
            targetPitch = Mathf.Lerp(neutralPitch, activationPitch, audioActivationT);
            audioMode = "low_arousal_activation";
        }
        else
        {
            targetVolume = neutralVolume;
            targetPitch = neutralPitch;
            audioMode = "target_zone_neutral";
        }

        currentVolume = Mathf.Lerp(currentVolume, targetVolume, Time.unscaledDeltaTime * audioLerpSpeed);
        currentPitch = Mathf.Lerp(currentPitch, targetPitch, Time.unscaledDeltaTime * audioLerpSpeed);

        audioSource.volume = currentVolume;
        audioSource.pitch = currentPitch;
    }

    private void UpdateDebug(StateMsg last)
    {
        if (debugText == null) return;

        string zone;
        if (arousalSmoothed >= highArousalThreshold) zone = "high";
        else if (arousalSmoothed <= lowArousalThreshold) zone = "low";
        else zone = "target";

        debugText.text =
            "seq=" + last.seq + "\n" +
            "arousal(raw)=" + last.arousal.ToString("F2") + "\n" +
            "arousal(ema)=" + arousalSmoothed.ToString("F2") + "\n" +
            "zone=" + zone + "\n" +
            "audio=" + audioMode + "\n" +
            "vol=" + currentVolume.ToString("F2") + " -> " + targetVolume.ToString("F2") + "\n" +
            "pitch=" + currentPitch.ToString("F2") + " -> " + targetPitch.ToString("F2") + "\n" +
            "conf=" + last.conf.ToString("F2") + "\n" +
            "ready=" + last.ready + "\n" +
            "udpAge=" + AffectState.UdpAgeUnscaled.ToString("F2") + "s";
    }
}
