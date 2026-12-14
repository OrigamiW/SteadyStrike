# SteadyStrike

[Simplified Chinese](README.zh-CN.md)

SteadyStrike is a Unity biofeedback prototype for a 90-second task under time pressure. It uses EmotiBit skin conductance and temperature to adjust the scene, sound and pace of play. A third mode adds short coaching prompts based on the player's current state and recent trend.

In a 35-person study, **27 participants preferred biofeedback with coaching** and **28 rated it the most supportive**.

| Baseline | Biofeedback | Biofeedback + coaching |
| :---: | :---: | :---: |
| ![Baseline](images/baseline.png) | ![Biofeedback](images/biofeedback.png) | ![Biofeedback + coaching](images/coaching.png) |

## What changes during play

| Key | Mode | Feedback |
| --- | --- | --- |
| 1 | Baseline | Fixed audiovisual settings and scheduled breaks |
| 2 | Biofeedback | Adaptive light, fog, camera field of view, sound and pacing |
| 3 | Biofeedback + coaching | Adaptive feedback plus prompts for focus, grounding and recovery |

All three modes include three-second reset windows at 27 and 54 seconds. The final phase begins at 72 seconds. Automatic prompts have a 13-second cooldown and pause during reset windows.

The [Python bridge](python/emotibit_to_unity_bridge.py) builds 17 features over an eight-second window. Two random forests estimate arousal and valence proxies up to four times per second. The bridge rescales each estimate using its recent history, smooths it and sends JSON to [Unity](unity/Assets/SteadyStrike/) over local UDP at a target rate of 20 Hz.

## Player study

Each of the 35 players tried all three modes, yielding **105 rounds** after practice. Players rated each round, then chose one mode for each of [five comparison questions](results/study_choices.csv). In the chart, **Biofeedback + AI** means biofeedback with coaching. The system selects from prewritten prompts using the estimated state and task phase.

![Player choices across the three modes. Coaching led on overall preference and perceived support. For least interruption, 15 chose baseline and 14 chose coaching.](images/preferences.svg)

Compared with biofeedback alone, players rated the timing of support higher with coaching (5.46 vs. 4.69 out of 7). They also reported more interruption on average (2.60 vs. 2.03). Unity recorded 141 prompts across the 35 coaching rounds, including two rounds with no prompts. None appeared during scheduled reset windows.

## Run a sensor-free preview

Use Python 3.12 in a virtual environment. From the repository root, run the following commands.

```bash
python -m pip install -r requirements.txt
python python/emotibit_to_unity_bridge.py --demo
```

The preview sends synthetic scores to `127.0.0.1:5005` in a repeating 20-second cycle. It needs no recordings or trained models. Press Ctrl+C to stop.

The original SteadyStrike prototype provides scripts for an existing Unity scene. Configure the UI, audio and prefabs in that scene.

1. Copy [SteadyStrike](unity/Assets/SteadyStrike/) into a Unity project's `Assets/` folder. Enable TextMesh Pro, Unity UI and the legacy Input Manager or Both.
2. Attach `UdpAffectReceiver`, `ConditionManager` and `AffectDirector` to an active object. Assign the camera, light, audio source and a TextMesh Pro debug label. Enter Play mode and press **2** to watch the scores and scene respond.
3. For mode **3**, add `CopingCoachPromptManager` to the active object. Assign a separate text object for the prompt and an optional Canvas Group. The prompt object is hidden between messages.
4. For timed rounds, add `GameManager`, a player with `CharacterController`, `PlayerMove` and `PlayerHealth`, and a `StressSpawner` linked to the player and a prefab. Optional `SessionLogger` writes local CSVs under `Application.persistentDataPath` when attached.

## Run with EmotiBit

Put a local feature table at `data/merged.csv`. Each row needs a `subject` group, a `label` (0, 1 or 2) and numeric predictors listed in [the trainer](python/fyp_train_export.py). Use all 17 live predictors for the sensor configuration described here. The full offline feature pool additionally includes pulse, respiration and demographic features.

```bash
python python/fyp_train_export.py
python python/emotibit_to_unity_bridge.py
```

The trainer writes four local pipelines to `outputs/`. Load only models you trained or trust. Configure EmotiBit OSC to send `/EmotiBit/0/EDA` and `/EmotiBit/0/TEMP1` to `127.0.0.1:12345`. The bridge also accepts `TEMP` and `THERM` as temperature channel names. It sends neutral values until both streams span at least five seconds. The `ready` flag switches to 1 after ten seconds of prediction history.

## Offline evaluation

The offline classifiers used a feature table derived from WESAD, separate from the player study. The table reports unweighted means of five subject-grouped folds. Scaling and recursive feature elimination were fitted within each training fold. The live feature set uses only predictors available to the bridge.

| Task and predictors | Accuracy | Macro F1 |
| --- | ---: | ---: |
| [Arousal proxy, live](results/results_live_binary.csv) | 85.22% | 0.835 |
| [Valence proxy, live](results/results_live_valence_binary.csv) | 92.00% | 0.911 |
| [Arousal proxy, full](results/results_binary.csv) | 88.37% | 0.866 |
| [Valence proxy, full](results/results_valence_binary.csv) | 92.00% | 0.911 |
| [Three classes, full](results/results_multiclass.csv) | 65.28% | 0.620 |

The arousal task separates label 2 from 0 and 1. The valence task uses only labels 0 (amusement) and 2 (stress), with 0 as the positive class.

Run `python -m unittest discover -s tests -v` to check the bridge and training pipeline using synthetic data.
