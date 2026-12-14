"""Evaluate subject-held-out random forests and export pipelines for the Unity bridge."""

from pathlib import Path

import matplotlib

matplotlib.use("Agg")  # Save plots on machines without a display.
import joblib
import matplotlib.pyplot as plt
import numpy as np
import pandas as pd
from sklearn.ensemble import RandomForestClassifier
from sklearn.feature_selection import RFE
from sklearn.metrics import (
    accuracy_score,
    classification_report,
    confusion_matrix,
    f1_score,
)
from sklearn.model_selection import GroupKFold
from sklearn.pipeline import Pipeline
from sklearn.preprocessing import StandardScaler

DATA_DIR = Path(__file__).resolve().parents[1]
DEFAULT_CSV_PATH = DATA_DIR / "data" / "merged.csv"
DEFAULT_OUTDIR = DATA_DIR / "outputs"

N_SPLITS = 5  # Capped by the number of distinct participants.
N_SELECT = 10  # Maximum number of features retained by RFE.
RANDOM_SEED = 0


# Candidate predictors for the full offline feature set.
BASE_FEATS = [
    "BVP_mean",
    "BVP_std",
    "BVP_min",
    "BVP_max",
    "EDA_phasic_mean",
    "EDA_phasic_std",
    "EDA_phasic_min",
    "EDA_phasic_max",
    "EDA_smna_mean",
    "EDA_smna_std",
    "EDA_smna_min",
    "EDA_smna_max",
    "EDA_tonic_mean",
    "EDA_tonic_std",
    "EDA_tonic_min",
    "EDA_tonic_max",
    "Resp_mean",
    "Resp_std",
    "Resp_min",
    "Resp_max",
    "TEMP_mean",
    "TEMP_std",
    "TEMP_min",
    "TEMP_max",
    "TEMP_slope",
    "BVP_peak_freq",
    "age",
    "height",
    "weight",
    "subject",
    "label",
]

# The live predictors must be computable from the EmotiBit streams.
LIVE_FEATURE_POOL = [
    "EDA_phasic_mean",
    "EDA_phasic_std",
    "EDA_phasic_min",
    "EDA_phasic_max",
    "EDA_smna_mean",
    "EDA_smna_std",
    "EDA_smna_min",
    "EDA_smna_max",
    "EDA_tonic_mean",
    "EDA_tonic_std",
    "EDA_tonic_min",
    "EDA_tonic_max",
    "TEMP_mean",
    "TEMP_std",
    "TEMP_min",
    "TEMP_max",
    "TEMP_slope",
    "subject",
    "label",
]


def load_csv(csv_path: Path) -> pd.DataFrame:
    df = pd.read_csv(csv_path, encoding="utf-8-sig")
    df = df.drop(columns=["Unnamed: 0", "index"], errors="ignore")
    if not {"subject", "label"}.issubset(df.columns):
        raise ValueError("The training CSV needs subject and label columns.")
    if df["subject"].isna().any() or df["subject"].nunique() < 2:
        raise ValueError("Provide a group for every row and at least two distinct groups.")
    if set(df["label"].unique()) != {0, 1, 2}:
        raise ValueError("Expected the three training labels 0, 1 and 2.")
    return df


def safe_feature_list(df: pd.DataFrame, feature_pool) -> list:
    cols = [c for c in feature_pool if c in df.columns]
    feat_cols = [c for c in cols if c not in ("subject", "label")]
    return feat_cols


def make_pipeline(n_select: int, n_feats: int, random_state: int = 0) -> Pipeline:
    """Use separate random forests for feature elimination and classification."""
    return Pipeline(
        [
            ("scaler", StandardScaler()),
            (
                "rfe",
                RFE(
                    estimator=RandomForestClassifier(
                        n_estimators=200, n_jobs=-1, random_state=random_state
                    ),
                    n_features_to_select=min(n_select, n_feats),
                    step=1,
                ),
            ),
            ("clf", RandomForestClassifier(n_estimators=300, n_jobs=-1, random_state=random_state)),
        ]
    )


def plot_cm(cm: np.ndarray, classes, out_png: Path, title="Confusion matrix"):
    fig = plt.figure(figsize=(4, 4))
    ax = fig.add_subplot(111)
    _ = ax.imshow(cm, interpolation="nearest")
    ax.set_title(title)
    tick_marks = np.arange(len(classes))
    ax.set_xticks(tick_marks)
    ax.set_xticklabels(classes, rotation=45, ha="right")
    ax.set_yticks(tick_marks)
    ax.set_yticklabels(classes)
    for i in range(cm.shape[0]):
        for j in range(cm.shape[1]):
            ax.text(j, i, cm[i, j], ha="center", va="center", fontsize=9)
    fig.tight_layout()
    plt.xlabel("Predicted")
    plt.ylabel("True")
    fig.savefig(out_png, dpi=160, bbox_inches="tight")
    plt.close(fig)


def run_group_cv(
    X: pd.DataFrame,
    y: pd.Series,
    groups: pd.Series,
    n_splits: int,
    n_select: int,
    task_name: str,
    outdir: Path,
):
    """Hold out entire participants in each fold.

    Return fold metrics, the pooled confusion matrix and each fold's selected features.
    """
    k = min(n_splits, groups.nunique())
    gkf = GroupKFold(n_splits=k)

    rows = []
    cm_sum = None
    selected_per_fold = []
    labels_sorted = sorted(np.unique(y).tolist())

    for fold, (tr, te) in enumerate(gkf.split(X, y, groups=groups), start=1):
        Xt, Xv = X.iloc[tr], X.iloc[te]
        yt, yv = y.iloc[tr], y.iloc[te]

        pipe = make_pipeline(n_select=n_select, n_feats=X.shape[1], random_state=fold)
        pipe.fit(Xt, yt)
        pv = pipe.predict(Xv)

        acc = accuracy_score(yv, pv)
        f1m = f1_score(yv, pv, average="macro", zero_division=0)
        rows.append({"fold": fold, "acc": acc, "f1_macro": f1m})

        cm = confusion_matrix(yv, pv, labels=labels_sorted)
        cm_sum = cm if cm_sum is None else (cm_sum + cm)

        rfe = pipe.named_steps["rfe"]
        keep_mask = rfe.support_
        feats_fold = [f for f, keep in zip(X.columns.tolist(), keep_mask) if keep]
        selected_per_fold.append(feats_fold)

        rep = classification_report(yv, pv, digits=3, zero_division=0)
        (outdir / f"{task_name}_fold{fold}_report.txt").write_text(rep, encoding="utf-8")

    res = pd.DataFrame(rows)
    means = res[["acc", "f1_macro"]].mean()
    res["fold"] = res["fold"].astype(str)
    res.loc["mean"] = ["mean", means["acc"], means["f1_macro"]]

    with open(outdir / f"{task_name}_selected_features_per_fold.txt", "w", encoding="utf-8") as f:
        f.writelines(f"Fold {i}: {', '.join(lst)}\n" for i, lst in enumerate(selected_per_fold, 1))

    flat = [x for lst in selected_per_fold for x in lst]
    freq = pd.Series(flat).value_counts().rename_axis("feature").reset_index(name="count")
    freq.to_csv(outdir / f"{task_name}_selected_feature_freq.csv", index=False)

    return res, cm_sum, selected_per_fold


def fit_and_export_model(
    X: pd.DataFrame,
    y: pd.Series,
    feature_names: list,
    outdir: Path,
    joblib_name: str,
    selected_txt_name: str,
    random_state: int = RANDOM_SEED,
    n_select: int = N_SELECT,
):
    pipe = make_pipeline(n_select=n_select, n_feats=X.shape[1], random_state=random_state)
    pipe.fit(X, y)
    joblib.dump({"pipeline": pipe, "features": feature_names}, outdir / joblib_name)

    sel_mask = pipe.named_steps["rfe"].support_
    sel_feats = [f for f, keep in zip(feature_names, sel_mask) if keep]
    (outdir / selected_txt_name).write_text("\n".join(sel_feats), encoding="utf-8")
    return pipe, sel_feats


def main():
    csv_path = DEFAULT_CSV_PATH
    outdir = DEFAULT_OUTDIR
    outdir.mkdir(parents=True, exist_ok=True)

    print("Reading", csv_path)
    df = load_csv(csv_path)

    # Offline task labels and candidate features.
    feats = safe_feature_list(df, BASE_FEATS)
    print(f"Full feature set ({len(feats)}): {feats}")

    X_full = df[feats].copy()
    y_multi = df["label"].astype(int)
    groups = df["subject"]
    y_bin = (y_multi == 2).astype(int)  # Only label 2 counts as high arousal.

    df_val = df[df["label"].isin([0, 2])].copy()
    X_val = df_val[feats].copy()
    y_val = df_val["label"].map({2: 0, 0: 1}).astype(int)
    groups_val = df_val["subject"]

    # Keep online training inputs aligned with compute_live_feature_row().
    live_feats = safe_feature_list(df, LIVE_FEATURE_POOL)
    print(f"Live feature set ({len(live_feats)}): {live_feats}")
    if len(live_feats) == 0:
        raise ValueError("The training CSV contains no predictors from LIVE_FEATURE_POOL.")

    X_live = df[live_feats].copy()
    X_live_val = df_val[live_feats].copy()

    print("GroupKFold for labels 0, 1 and 2 with all features")
    res_multi, cm_multi, _ = run_group_cv(
        X=X_full,
        y=y_multi,
        groups=groups,
        n_splits=N_SPLITS,
        n_select=N_SELECT,
        task_name="multiclass",
        outdir=outdir,
    )
    res_multi.to_csv(outdir / "results_multiclass.csv", index=False)
    classes_multi = sorted(y_multi.unique().tolist())
    plot_cm(
        cm_multi,
        classes=[str(c) for c in classes_multi],
        out_png=outdir / "cm_multiclass.png",
        title="Confusion Matrix (multiclass)",
    )

    print("GroupKFold for arousal (2 vs. 0 and 1) with all features")
    res_bin, cm_bin, _ = run_group_cv(
        X=X_full,
        y=y_bin,
        groups=groups,
        n_splits=N_SPLITS,
        n_select=N_SELECT,
        task_name="binary",
        outdir=outdir,
    )
    res_bin.to_csv(outdir / "results_binary.csv", index=False)
    plot_cm(
        cm_bin,
        classes=["not-high(0/1)", "high(2)"],
        out_png=outdir / "cm_binary.png",
        title="Confusion Matrix (binary: 2 vs 0/1)",
    )

    print("GroupKFold for valence (stress vs. amusement) with all features")
    res_val, cm_val, _ = run_group_cv(
        X=X_val,
        y=y_val,
        groups=groups_val,
        n_splits=N_SPLITS,
        n_select=N_SELECT,
        task_name="valence_binary",
        outdir=outdir,
    )
    res_val.to_csv(outdir / "results_valence_binary.csv", index=False)
    plot_cm(
        cm_val,
        classes=["negative(stress)", "positive(amusement)"],
        out_png=outdir / "cm_valence_binary.png",
        title="Confusion Matrix (valence binary: stress vs amusement)",
    )

    print("GroupKFold for arousal with live features")
    res_live_bin, cm_live_bin, _ = run_group_cv(
        X=X_live,
        y=y_bin,
        groups=groups,
        n_splits=N_SPLITS,
        n_select=min(N_SELECT, len(live_feats)),
        task_name="live_binary",
        outdir=outdir,
    )
    res_live_bin.to_csv(outdir / "results_live_binary.csv", index=False)
    plot_cm(
        cm_live_bin,
        classes=["not-high(0/1)", "high(2)"],
        out_png=outdir / "cm_live_binary.png",
        title="Confusion Matrix (live binary: 2 vs 0/1)",
    )

    print("GroupKFold for valence with live features")
    res_live_val, cm_live_val, _ = run_group_cv(
        X=X_live_val,
        y=y_val,
        groups=groups_val,
        n_splits=N_SPLITS,
        n_select=min(N_SELECT, len(live_feats)),
        task_name="live_valence_binary",
        outdir=outdir,
    )
    res_live_val.to_csv(outdir / "results_live_valence_binary.csv", index=False)
    plot_cm(
        cm_live_val,
        classes=["negative(stress)", "positive(amusement)"],
        out_png=outdir / "cm_live_valence_binary.png",
        title="Confusion Matrix (live valence binary: stress vs amusement)",
    )

    print("Fitting and exporting the full-feature arousal model")
    fit_and_export_model(
        X=X_full,
        y=y_bin,
        feature_names=feats,
        outdir=outdir,
        joblib_name="fyp_pipeline.joblib",
        selected_txt_name="selected_features_deploy.txt",
    )

    print("Fitting and exporting the full-feature valence model")
    fit_and_export_model(
        X=X_val,
        y=y_val,
        feature_names=feats,
        outdir=outdir,
        joblib_name="fyp_valence_pipeline.joblib",
        selected_txt_name="selected_features_valence_deploy.txt",
    )

    # The Unity bridge loads these two pipelines.
    print("Fitting and exporting the live arousal model")
    fit_and_export_model(
        X=X_live,
        y=y_bin,
        feature_names=live_feats,
        outdir=outdir,
        joblib_name="fyp_live_arousal_pipeline.joblib",
        selected_txt_name="selected_features_live_arousal_deploy.txt",
    )

    print("Fitting and exporting the live valence model")
    fit_and_export_model(
        X=X_live_val,
        y=y_val,
        feature_names=live_feats,
        outdir=outdir,
        joblib_name="fyp_live_valence_pipeline.joblib",
        selected_txt_name="selected_features_live_valence_deploy.txt",
    )

    print("\n=== Summary ===")
    print("Multiclass (0/1/2) CV mean:\n", res_multi.loc["mean"])
    print("\nBinary (2 vs 0/1) CV mean:\n", res_bin.loc["mean"])
    print("\nValence Binary (stress vs amusement) CV mean:\n", res_val.loc["mean"])
    print("\nLive Binary (2 vs 0/1) CV mean:\n", res_live_bin.loc["mean"])
    print("\nLive Valence Binary (stress vs amusement) CV mean:\n", res_live_val.loc["mean"])
    print(f"\nSaved files in {outdir.resolve()}")
    print("-> Full features: fyp_pipeline.joblib, fyp_valence_pipeline.joblib")
    print("-> Live features: fyp_live_arousal_pipeline.joblib, fyp_live_valence_pipeline.joblib")
    print("-> results_*.csv, cm_*.png, selected_features_*.txt")


if __name__ == "__main__":
    main()
