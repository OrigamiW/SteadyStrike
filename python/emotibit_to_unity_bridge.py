"""Stream estimated affect from EmotiBit OSC to Unity over local UDP."""

import argparse
import json
import socket
import threading
import time
from collections import deque
from pathlib import Path

import joblib
import numpy as np
import pandas as pd
from pythonosc.dispatcher import Dispatcher
from pythonosc.osc_server import ThreadingOSCUDPServer

# Unity UDP destination
UNITY_IP = "127.0.0.1"
UNITY_PORT = 5005

# EmotiBit OSC listener
OSC_IP = "127.0.0.1"
OSC_PORT = 12345

DATA_DIR = Path(__file__).resolve().parents[1]
AROUSAL_JOBLIB_PATH = DATA_DIR / "outputs" / "fyp_live_arousal_pipeline.joblib"
VALENCE_JOBLIB_PATH = DATA_DIR / "outputs" / "fyp_live_valence_pipeline.joblib"

SEND_HZ = 20.0
PREDICT_HZ = 4.0
WINDOW_SEC = 8.0
MIN_WINDOW_SEC = 5.0
MAX_BUFFER_SEC = 12.0

# Approximate tonic EDA with a trailing mean.
TONIC_SMOOTH_SEC = 2.0
EPS = 1e-8

# Scale low-variance model outputs to the range used by the Unity scene.
RESCALE_WINDOW_SEC = 45.0
RESCALE_WARMUP_SEC = 10.0
AROUSAL_MIN_SPAN = 0.003
VALENCE_MIN_SPAN = 0.04
RESCALE_ALPHA = 0.35  # Weight of the newest rescaled value in the moving average.

PRINT_RAW = False  # Log each incoming sensor sample.
PRINT_RF = False  # Compare model probabilities with the values sent to Unity.

lock = threading.Lock()

arousal_pipe = None
arousal_feats = None
valence_pipe = None
valence_feats = None

eda_buf = deque()  # [(t, value), ...]
temp_buf = deque()
ppg_ir_buf = deque()
hr_buf = deque()

# Each model has its own rolling probability history.
rf_arousal_hist = deque()  # [(t, raw_arousal)]
rf_valence_hist = deque()  # [(t, raw_valence)]

latest = {
    "eda": None,
    "temp": None,
    "ppg_ir": None,
    "hr": None,
}

NEUTRAL = {
    "arousal": 0.5,
    "valence": 0.5,
    "conf": 0.0,
    "ready": False,
    "raw_arousal": 0.5,
    "raw_valence": 0.5,
}

# Previous smoothed values for each channel.
last_scaled = {
    "arousal": None,
    "valence": None,
}


def now_ms() -> int:
    return int(time.time() * 1000)


def clamp01(x: float) -> float:
    return max(0.0, min(1.0, float(x)))


def certainty_from_proba(p: float) -> float:
    # The midpoint maps to zero certainty and either endpoint to one.
    return clamp01(2.0 * abs(float(p) - 0.5))


def append_sample(buf: deque, value: float):
    ts = time.time()
    if not np.isfinite(value):
        return
    buf.append((ts, float(value)))
    cutoff = ts - MAX_BUFFER_SEC
    while buf and buf[0][0] < cutoff:
        buf.popleft()


def append_rf_hist(buf: deque, value: float):
    ts = time.time()
    if not np.isfinite(value):
        return
    buf.append((ts, float(value)))
    cutoff = ts - RESCALE_WINDOW_SEC
    while buf and buf[0][0] < cutoff:
        buf.popleft()


def _prune_and_get_window(buf: deque, now_t: float, window_sec: float):
    cutoff = now_t - window_sec
    while buf and buf[0][0] < now_t - MAX_BUFFER_SEC:
        buf.popleft()
    xs = [(t, v) for (t, v) in buf if t >= cutoff]
    if not xs:
        return np.array([], dtype=float), np.array([], dtype=float)
    t_arr = np.array([t for t, _ in xs], dtype=float)
    v_arr = np.array([v for _, v in xs], dtype=float)
    t_arr = t_arr - t_arr[0]
    return t_arr, v_arr


def _safe_stats(prefix: str, x: np.ndarray) -> dict:
    if x.size == 0:
        return {
            f"{prefix}_mean": 0.0,
            f"{prefix}_std": 0.0,
            f"{prefix}_min": 0.0,
            f"{prefix}_max": 0.0,
        }
    return {
        f"{prefix}_mean": float(np.mean(x)),
        f"{prefix}_std": float(np.std(x)),
        f"{prefix}_min": float(np.min(x)),
        f"{prefix}_max": float(np.max(x)),
    }


def _slope(x_time: np.ndarray, x_value: np.ndarray) -> float:
    if x_time.size < 2 or np.allclose(x_value, x_value[0]):
        return 0.0
    x = x_time - np.mean(x_time)
    y = x_value - np.mean(x_value)
    denom = float(np.sum(x * x))
    if denom < EPS:
        return 0.0
    return float(np.sum(x * y) / denom)


def compute_live_feature_row() -> dict | None:
    now_t = time.time()
    t_eda, eda = _prune_and_get_window(eda_buf, now_t, WINDOW_SEC)
    t_temp, temp = _prune_and_get_window(temp_buf, now_t, WINDOW_SEC)

    if eda.size < 10 or temp.size < 5:
        return None
    if t_eda.size < 2 or t_temp.size < 2:
        return None
    if (t_eda[-1] - t_eda[0]) < MIN_WINDOW_SEC or (t_temp[-1] - t_temp[0]) < MIN_WINDOW_SEC:
        return None

    eda_fs = max(1.0, eda.size / max(t_eda[-1] - t_eda[0], 1e-6))
    tonic_win = max(3, round(eda_fs * TONIC_SMOOTH_SEC))

    eda_series = pd.Series(eda)
    tonic = eda_series.rolling(window=tonic_win, min_periods=1).mean().to_numpy(dtype=float)
    phasic = eda - tonic
    smna = np.maximum(np.diff(phasic, prepend=phasic[0]), 0.0)

    row = {}
    row.update(_safe_stats("EDA_phasic", phasic))
    row.update(_safe_stats("EDA_smna", smna))
    row.update(_safe_stats("EDA_tonic", tonic))
    row.update(_safe_stats("TEMP", temp))
    row["TEMP_slope"] = _slope(t_temp, temp)

    return row


def adaptive_rescale(
    raw_value: float,
    hist: deque,
    min_span: float,
    now_t: float,
) -> tuple[float, bool]:
    """Scale the current probability using its recent 10th and 90th percentiles.

    Return the unscaled probability and a false readiness flag during warmup.
    If the percentile range is too narrow, center a minimum span on the median.
    """
    cutoff = now_t - RESCALE_WINDOW_SEC
    while hist and hist[0][0] < cutoff:
        hist.popleft()

    if len(hist) < 8:
        return clamp01(raw_value), False

    t0 = hist[0][0]
    if (now_t - t0) < RESCALE_WARMUP_SEC:
        return clamp01(raw_value), False

    vals = np.array([v for _, v in hist], dtype=float)
    q10, q90 = np.quantile(vals, [0.10, 0.90])
    span = float(q90 - q10)

    if span < min_span:
        med = float(np.median(vals))
        q10 = med - min_span / 2.0
        q90 = med + min_span / 2.0

    scaled = (raw_value - q10) / max(q90 - q10, EPS)
    return clamp01(scaled), True


def ema_update(prev: float | None, x: float, alpha: float) -> float:
    if prev is None:
        return float(x)
    return float(prev + alpha * (x - prev))


def record_sample(channel: str, buf: deque, args: tuple):
    if not args:
        return
    try:
        value = float(args[0])
    except (TypeError, ValueError, OverflowError):
        return
    if not np.isfinite(value):
        return
    with lock:
        latest[channel] = value
        append_sample(buf, value)
    if PRINT_RAW:
        print(f"[RAW] {channel}: {value:.6f}")


def on_eda(address, *args):
    record_sample("eda", eda_buf, args)


def on_temp(address, *args):
    record_sample("temp", temp_buf, args)


def on_ppg_ir(address, *args):
    record_sample("ppg_ir", ppg_ir_buf, args)


def on_hr(address, *args):
    record_sample("hr", hr_buf, args)


def predict_once() -> dict | None:
    with lock:
        feat_row = compute_live_feature_row()

    if feat_row is None:
        # A dropped input stream must not leave Unity replaying a stale score.
        rf_arousal_hist.clear()
        rf_valence_hist.clear()
        last_scaled.update(arousal=None, valence=None)
        return None

    missing_a = [c for c in arousal_feats if c not in feat_row]
    missing_v = [c for c in valence_feats if c not in feat_row]
    if missing_a:
        raise ValueError(f"Missing live features for the arousal model: {missing_a}")
    if missing_v:
        raise ValueError(f"Missing live features for the valence model: {missing_v}")

    x_arousal = pd.DataFrame([{c: feat_row[c] for c in arousal_feats}])
    x_valence = pd.DataFrame([{c: feat_row[c] for c in valence_feats}])

    raw_arousal = float(arousal_pipe.predict_proba(x_arousal)[0, 1])
    raw_valence = float(valence_pipe.predict_proba(x_valence)[0, 1])

    now_t = time.time()
    append_rf_hist(rf_arousal_hist, raw_arousal)
    append_rf_hist(rf_valence_hist, raw_valence)

    # Rescale each model independently before smoothing.
    scaled_arousal, aro_ready = adaptive_rescale(
        raw_value=raw_arousal, hist=rf_arousal_hist, min_span=AROUSAL_MIN_SPAN, now_t=now_t
    )
    scaled_valence, val_ready = adaptive_rescale(
        raw_value=raw_valence, hist=rf_valence_hist, min_span=VALENCE_MIN_SPAN, now_t=now_t
    )

    last_scaled["arousal"] = ema_update(last_scaled["arousal"], scaled_arousal, RESCALE_ALPHA)
    last_scaled["valence"] = ema_update(last_scaled["valence"], scaled_valence, RESCALE_ALPHA)

    conf_a = certainty_from_proba(raw_arousal)
    conf_v = certainty_from_proba(raw_valence)
    conf = clamp01(0.5 * conf_a + 0.5 * conf_v)

    return {
        "arousal": clamp01(last_scaled["arousal"]),
        "valence": clamp01(last_scaled["valence"]),
        "conf": conf,
        "ready": aro_ready and val_ready,
        "raw_arousal": raw_arousal,
        "raw_valence": raw_valence,
    }


def encode_packet(seq, pred):
    msg = {
        "seq": seq,
        "t_send_ms": now_ms(),
        "arousal": float(pred["arousal"]),
        "valence": float(pred["valence"]),
        "conf": float(pred["conf"]),
        "ready": int(pred["ready"]),
    }
    return json.dumps(msg, allow_nan=False).encode("utf-8")


def demo_prediction(elapsed):
    """Synthetic low, neutral and high values for exercising Unity feedback."""
    arousal = 0.5 + 0.4 * np.sin(2 * np.pi * elapsed / 20.0)
    return {"arousal": arousal, "valence": 1.0 - arousal, "conf": 1.0, "ready": True}


def sender_loop(demo=False):
    send_dt = 1.0 / SEND_HZ
    pred_dt = 1.0 / PREDICT_HZ
    start = next_pred = next_send = time.monotonic()
    seq = 0
    last_pred = NEUTRAL
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as udp_sock:
        while True:
            now = time.monotonic()
            if now >= next_pred:
                if demo:
                    last_pred = demo_prediction(now - start)
                else:
                    last_pred = predict_once() or NEUTRAL
                if PRINT_RF and not demo:
                    print(
                        f"[RF] raw_aro={last_pred['raw_arousal']:.3f} raw_val={last_pred['raw_valence']:.3f} "
                        f"-> send_aro={last_pred['arousal']:.3f} send_val={last_pred['valence']:.3f} "
                        f"conf={last_pred['conf']:.3f} ready={last_pred['ready']}"
                    )
                next_pred += pred_dt
                if next_pred <= now:
                    next_pred = now + pred_dt

            udp_sock.sendto(encode_packet(seq, last_pred), (UNITY_IP, UNITY_PORT))
            seq += 1
            next_send += send_dt
            remaining = next_send - time.monotonic()
            if remaining > 0:
                time.sleep(remaining)
            else:
                next_send = time.monotonic()


def make_dispatcher():
    dispatcher = Dispatcher()
    dispatcher.map("/EmotiBit/0/EDA", on_eda)
    dispatcher.map("/EmotiBit/0/TEMP1", on_temp)
    dispatcher.map("/EmotiBit/0/TEMP", on_temp)
    dispatcher.map("/EmotiBit/0/THERM", on_temp)
    dispatcher.map("/EmotiBit/0/PPG:IR", on_ppg_ir)
    dispatcher.map("/EmotiBit/0/HR", on_hr)

    return dispatcher


def load_models():
    global arousal_pipe, arousal_feats, valence_pipe, valence_feats
    for path in (AROUSAL_JOBLIB_PATH, VALENCE_JOBLIB_PATH):
        if not path.is_file():
            raise FileNotFoundError(f"Missing {path}. Run fyp_train_export.py or use --demo.")

    # Use only local bundles created by the training script.
    arousal_bundle = joblib.load(AROUSAL_JOBLIB_PATH)
    arousal_pipe = arousal_bundle["pipeline"]
    arousal_feats = arousal_bundle["features"]
    valence_bundle = joblib.load(VALENCE_JOBLIB_PATH)
    valence_pipe = valence_bundle["pipeline"]
    valence_feats = valence_bundle["features"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--demo", action="store_true", help="Send synthetic values without sensors or model files"
    )
    args = parser.parse_args()
    print(f"[UDP] Sending to Unity {UNITY_IP}:{UNITY_PORT}")
    if args.demo:
        print("[Demo] Synthetic 20-second cycle. Press Ctrl+C to stop.")
        sender_loop(demo=True)
        return

    load_models()
    with ThreadingOSCUDPServer((OSC_IP, OSC_PORT), make_dispatcher()) as server:
        print(f"[OSC] Listening on {OSC_IP}:{OSC_PORT}")
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            sender_loop()
        finally:
            server.shutdown()
            thread.join()


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
