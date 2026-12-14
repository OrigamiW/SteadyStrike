using UnityEngine;

public static class AffectState
{
    public static int Seq = 0;
    public static long PythonSendMs = -1;
    public static int Ready = -1; // -1 = not provided by Python, 0 = warm-up/not ready, 1 = ready

    public static float ArousalRaw = 0f;
    public static float Arousal = 0f;
    public static float Valence = 0.5f;
    public static float Conf = 0f;

    // Scaled time for the in-game prompt timeout.
    public static float LastReceiveTime = -999f;

    // Use the session clock for packet age, including when the game is paused.
    public static float LastReceiveUnscaledTime = -999f;
    public static int PacketsReceived = 0;

    public static bool HasReceivedPacket
    {
        get { return PacketsReceived > 0; }
    }

    public static float UdpAgeUnscaled
    {
        get
        {
            if (!HasReceivedPacket) return 999f;
            return Mathf.Max(0f, Time.unscaledTime - LastReceiveUnscaledTime);
        }
    }
}
