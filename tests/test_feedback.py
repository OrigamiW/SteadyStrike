"""Synthetic tests for the OSC input, feature extraction and Unity wire format."""

import json
import sys
import unittest
from collections import deque
from pathlib import Path
from unittest.mock import patch

import numpy as np
from pythonosc.osc_message_builder import OscMessageBuilder

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "python"))

import emotibit_to_unity_bridge as bridge
from fyp_train_export import LIVE_FEATURE_POOL


class FeedbackTests(unittest.TestCase):
    def setUp(self):
        for buf in (
            bridge.eda_buf,
            bridge.temp_buf,
            bridge.rf_arousal_hist,
            bridge.rf_valence_hist,
        ):
            buf.clear()
        bridge.last_scaled.update(arousal=None, valence=None)

    def test_osc_channels(self):
        dispatcher = bridge.make_dispatcher()
        for channel in ("EDA", "TEMP", "TEMP1", "THERM"):
            message = OscMessageBuilder(address=f"/EmotiBit/0/{channel}")
            message.add_arg(1.5)
            dispatcher.call_handlers_for_packet(message.build().dgram, ("127.0.0.1", 0))
        self.assertEqual([x for _, x in bridge.eda_buf], [1.5])
        self.assertEqual([x for _, x in bridge.temp_buf], [1.5] * 3)

    def test_invalid_samples(self):
        for invalid in (None, "not-a-value", np.nan, np.inf):
            bridge.on_eda("EDA", invalid)
        self.assertFalse(bridge.eda_buf)

    def test_features_require_both_streams_and_cover_live_pool(self):
        with patch.object(bridge.time, "time", return_value=10):
            bridge.eda_buf.extend((i / 2, 1.0) for i in range(8, 21))
            self.assertIsNone(bridge.compute_live_feature_row())
            bridge.temp_buf.extend((i, 30.0 + i * 0.1) for i in range(4, 11))
            row = bridge.compute_live_feature_row()
        self.assertEqual(set(row), set(LIVE_FEATURE_POOL) - {"subject", "label"})
        self.assertEqual(len(row), 17)
        self.assertAlmostEqual(row["TEMP_slope"], 0.1)
        self.assertAlmostEqual(row["EDA_phasic_max"], 0.0)
        self.assertAlmostEqual(row["EDA_tonic_mean"], 1.0)

    def test_signal_loss_clears_predictions(self):
        bridge.rf_arousal_hist.append((1, 0.9))
        bridge.last_scaled.update(arousal=0.8, valence=0.2)
        self.assertIsNone(bridge.predict_once())
        self.assertFalse(bridge.rf_arousal_hist)
        self.assertEqual(bridge.last_scaled, {"arousal": None, "valence": None})

    def test_warmup_and_narrow_distributions(self):
        history = deque((i, 0.4) for i in range(11))
        self.assertEqual(bridge.adaptive_rescale(0.4, history, 0.04, 9), (0.4, False))
        score, ready = bridge.adaptive_rescale(0.4, history, 0.04, 10)
        self.assertTrue(ready)
        self.assertAlmostEqual(score, 0.5)
        self.assertEqual(bridge.adaptive_rescale(0.9, history, 0.04, 10), (1.0, True))

    def test_demo_and_udp_contract(self):
        for t, expected in [(0, 0.5), (5, 0.9), (15, 0.1)]:
            packet = json.loads(bridge.encode_packet(3, bridge.demo_prediction(t)))
            self.assertEqual(
                set(packet), {"seq", "t_send_ms", "arousal", "valence", "conf", "ready"}
            )
            self.assertEqual(packet["seq"], 3)
            self.assertIs(type(packet["ready"]), int)
            self.assertEqual(packet["ready"], 1)
            self.assertAlmostEqual(packet["arousal"], expected)
        neutral = json.loads(bridge.encode_packet(4, bridge.NEUTRAL))
        self.assertEqual(neutral["ready"], 0)
        self.assertEqual(neutral["conf"], 0)
