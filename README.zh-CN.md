# SteadyStrike

[English](README.md)

SteadyStrike 是一款基于 Unity 的生物反馈原型。玩家在 90 秒内完成限时任务，系统根据 EmotiBit 采集的皮肤电和皮肤温度信号调节画面、声音和游戏节奏。开启教练模式后，系统还会结合玩家当前状态和近期变化给出简短提示。

在 35 人参与的研究中，**27 人最喜欢生物反馈加教练提示的模式**，**28 人认为该模式最能提供支持**。

| 基线 | 生物反馈 | 生物反馈与教练提示 |
| :---: | :---: | :---: |
| ![基线](images/baseline.png) | ![生物反馈](images/biofeedback.png) | ![生物反馈与教练提示](images/coaching.png) |

## 三种游戏模式

| 按键 | 模式 | 反馈方式 |
| --- | --- | --- |
| 1 | 基线 | 视听参数固定，按预定时间安排调整窗口 |
| 2 | 生物反馈 | 动态调节光照、雾效、相机视野、声音和游戏节奏 |
| 3 | 生物反馈加教练提示 | 在自适应反馈基础上，增加帮助玩家集中注意力、稳定状态和恢复节奏的提示 |

三种模式均在第 27 秒和第 54 秒进入持续 3 秒的调整窗口，第 72 秒进入最后阶段。自动提示至少间隔 13 秒，调整窗口内暂停提示。

[Python 桥接程序](python/emotibit_to_unity_bridge.py) 使用 8 秒滑动窗口构建 17 个特征。两个随机森林每秒最多估计 4 次唤醒度和情绪效价的代理指标。程序依据各指标的近期分布分别缩放、平滑，随后以每秒 20 次的目标频率通过本机 UDP 向 [Unity](unity/Assets/SteadyStrike/) 发送 JSON 消息。

## 玩家研究

35 名玩家分别体验了三种模式，扣除练习后共 **105 个回合**。每轮结束后，玩家为该轮体验评分。最后，玩家针对[五个比较问题](results/study_choices.csv)各选出一种模式。系统根据估计状态和任务阶段，从预先编写的提示语中选择内容。

| 比较项目（人数） | 基线 | 仅生物反馈 | 生物反馈加教练提示 |
| --- | ---: | ---: | ---: |
| 最有助于在压力下发挥 | 1 | 9 | 25 |
| 最有助于自我调节 | 1 | 13 | 21 |
| 最有支持感 | 1 | 6 | 28 |
| 干扰最少 | 15 | 6 | 14 |
| 总体最喜欢 | 1 | 7 | 27 |

与仅提供生物反馈相比，开启教练提示后，玩家对支持时机的平均评分更高（满分 7 分，5.46 对 4.69），感受到的干扰也略高（2.60 对 2.03）。Unity 在 35 个教练模式回合中记录到 141 次提示，其中 2 个回合未出现提示。所有提示都避开了预定调整窗口。

## 无传感器预览

建议使用 Python 3.12 虚拟环境，在仓库根目录运行以下命令。

```bash
python -m pip install -r requirements.txt
python python/emotibit_to_unity_bridge.py --demo
```

预览程序以 20 秒为周期，将合成分数发送到 `127.0.0.1:5005`，无需采集记录或模型文件。按 Ctrl+C 停止。

原版 SteadyStrike 提供 Unity 脚本，场景、界面、音频和预制体需要在现有工程中配置。

1. 将 [SteadyStrike](unity/Assets/SteadyStrike/) 复制到 Unity 工程的 `Assets/` 下。启用 TextMesh Pro 和 Unity UI，将输入方式设为旧版 Input Manager 或 Both。
2. 在启用状态的对象上挂载 `UdpAffectReceiver`、`ConditionManager` 和 `AffectDirector`，绑定相机、灯光、音源和显示调试信息的 TextMesh Pro 文本。进入播放模式，按 **2** 即可观察分数与画面的变化。
3. 体验模式 **3** 时，在同一对象上挂载 `CopingCoachPromptManager`。为提示单独配置文本对象，还可绑定 Canvas Group。两次提示之间，程序会隐藏提示对象。
4. 如需计时回合，添加 `GameManager`，为玩家挂载 `CharacterController`、`PlayerMove`、`PlayerHealth`，再为 `StressSpawner` 绑定玩家与预制体。可选的 `SessionLogger` 挂载后会将 CSV 日志写入本机的 `Application.persistentDataPath`。

## 接入 EmotiBit

将本地特征表放在 `data/merged.csv`。每行包含分组列 `subject`、标签列 `label`（0、1、2）以及[训练脚本](python/fyp_train_export.py)列出的数值特征。要使用上述传感器配置，需提供全部 17 个实时特征。完整的离线特征池还包括脉搏、呼吸和人口统计特征。

```bash
python python/fyp_train_export.py
python python/emotibit_to_unity_bridge.py
```

训练脚本在 `outputs/` 下生成四个本地模型管线。请仅加载自行训练或来源可信的模型。将 EmotiBit 的 `/EmotiBit/0/EDA` 和 `/EmotiBit/0/TEMP1` 两路 OSC 消息发往 `127.0.0.1:12345`。温度通道也支持 `TEMP` 和 `THERM`。两路信号均覆盖至少 5 秒后才开始预测，在此之前程序发送中性值。累积 10 秒预测历史后，`ready` 变为 1。

## 离线评估

离线分类器使用由 WESAD 数据集提取的特征表，与上面的玩家研究分开评估。下表为按受试者分组的五折交叉验证结果，各折等权平均。每折单独在训练集上完成标准化和递归特征消除。实时特征组只使用桥接程序能够提取的特征。

| 任务与特征组 | 准确率 | 宏平均 F1 |
| --- | ---: | ---: |
| [唤醒度代理指标，实时特征](results/results_live_binary.csv) | 85.22% | 0.835 |
| [效价代理指标，实时特征](results/results_live_valence_binary.csv) | 92.00% | 0.911 |
| [唤醒度代理指标，完整特征](results/results_binary.csv) | 88.37% | 0.866 |
| [效价代理指标，完整特征](results/results_valence_binary.csv) | 92.00% | 0.911 |
| [三分类，完整特征](results/results_multiclass.csv) | 65.28% | 0.620 |

唤醒度任务将标签 2 与标签 0、1 分开。效价任务只使用标签 0（愉悦）和 2（压力），其中 0 对应正类。

运行 `python -m unittest discover -s tests -v`，即可使用合成数据检查桥接程序和训练流程。
