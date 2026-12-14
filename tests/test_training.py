"""Exercise the trainer with a small synthetic table, including local export and reload."""

import io
import sys
import unittest
from contextlib import redirect_stdout
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

import numpy as np
import pandas as pd

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "python"))

import emotibit_to_unity_bridge as bridge
import fyp_train_export as train


class TrainingTests(unittest.TestCase):
    def test_subject_and_label_excluded(self):
        df = pd.DataFrame(columns=train.BASE_FEATS)
        features = train.safe_feature_list(df, train.LIVE_FEATURE_POOL)
        self.assertEqual(len(features), 17)
        self.assertTrue(set(features).isdisjoint({"subject", "label"}))

    def test_saved_fold_means(self):
        root = Path(__file__).resolve().parents[1]
        files = list((root / "results").glob("results_*.csv"))
        self.assertEqual(len(files), 5)
        for path in files:
            rows = pd.read_csv(path, index_col="fold")
            self.assertEqual(list(rows.index), ["1", "2", "3", "4", "5", "mean"])
            np.testing.assert_allclose(rows.loc["mean"], rows.iloc[:5].mean(), atol=1e-12, rtol=0)

    def test_synthetic_training_and_bridge(self):
        # Keep feature elimination, CV and model export intact while reducing tree counts.
        make_pipeline = train.make_pipeline

        def tiny_pipeline(*args, **kwargs):
            return make_pipeline(*args, **kwargs).set_params(
                rfe__estimator__n_estimators=2,
                rfe__estimator__n_jobs=1,
                clf__n_estimators=3,
                clf__n_jobs=1,
            )

        rng = np.random.default_rng(7)
        cols = [c for c in train.LIVE_FEATURE_POOL if c not in ("subject", "label")]
        frame = pd.DataFrame(rng.random((30, len(cols))), columns=cols)
        frame["subject"] = np.repeat(np.arange(5), 6)
        frame["label"] = np.tile([0, 1, 2], 10)
        frame["BVP_mean"] = rng.random(30)

        with TemporaryDirectory() as temp:
            root = Path(temp)
            source = root / "features.csv"
            frame.to_csv(source, index=False)
            with (
                patch.object(train, "make_pipeline", tiny_pipeline),
                patch.object(train, "DEFAULT_CSV_PATH", source),
                patch.object(train, "DEFAULT_OUTDIR", root),
                redirect_stdout(io.StringIO()),
            ):
                train.main()
            self.assertEqual(len(list(root.glob("results_*.csv"))), 5)
            self.assertEqual(len(list(root.glob("*.joblib"))), 4)
            self.assertEqual(len(list(root.glob("cm_*.png"))), 5)
            with (
                patch.object(
                    bridge, "AROUSAL_JOBLIB_PATH", root / "fyp_live_arousal_pipeline.joblib"
                ),
                patch.object(
                    bridge, "VALENCE_JOBLIB_PATH", root / "fyp_live_valence_pipeline.joblib"
                ),
                patch.object(
                    bridge, "compute_live_feature_row", return_value=frame.iloc[0][cols].to_dict()
                ),
            ):
                bridge.load_models()
                self.assertEqual(bridge.arousal_feats, cols)
                self.assertEqual(bridge.valence_feats, cols)
                pred = bridge.predict_once()
                for key in ("arousal", "valence", "conf"):
                    self.assertTrue(0 <= pred[key] <= 1)
