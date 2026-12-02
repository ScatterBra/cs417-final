# 客户需求与验收（Client Briefs & Evaluation）交付说明

负责人：Ziyang Li　|　分支：`client-evaluation`（个人 fork `LiZiyang-Evaluation`）　|　Unity 6000.5.6f1，URP，主场景 `Assets/Scenes/SampleScene.unity`

本模块把“客户需求清单”从手动勾选的文字列表改成了**结构化规则 + 唯一评估器**：
- 建造时实时检查，清单逐条打勾或失效，问题可以点击定位；
- 提交后冻结一次结果、只发一次奖励；
- 客户 NPC 沿运行时 NavMesh 参观房子并当场反应；
- 最后给出评级报告，可返回修改、重播参观、领取奖励并进入下一关。

---

## 1. 文件清单

**新增（`Assets/Scripts/Evaluation/`）**

| 文件 | 职责 |
| --- | --- |
| `EvaluationModel.cs` | 数据模型：`RuleKind`（16 种规则）、`RequirementSpec`、`RequirementResult`、`RoomReport`、`RoomAttributes`、`CommissionResult`、`EvalFocus` |
| `EvaluationConfig.cs` | 所有阈值与权重（及格线、评级、星级、各属性系数、实时检查节流间隔） |
| `RoomTypes.cs` | 8 种房型定义：核心家具需求、私密／安静标记、优先级、显示名 |
| `SpaceAnalysis.cs` | 空间分析：封闭区域洪水填充、按层识别房间、家具归属、门窗与室外采光、¼ 格通行图、楼梯入口／出口、楼梯井、可达性 |
| `BriefRules.cs` | 把 Brief 解析成有序规则列表：故事数据里写好的规则在前，通用硬规则自动补上；旧 Brief 从旧字段转换；全部玩家文案集中生成 |
| `CommissionEvaluator.cs` | **唯一评估器**。规则判定、8 项房间属性、满意度、评级、星级、原因与修复建议、问题坐标；`StateHash` 用来做脏检查 |
| `EvaluationService.cs` | 场景单例：节流脏检查（0.25 s），`Live` 是实时结果，`EvaluateForSubmit()` 返回冻结副本，`Changed` 事件 |
| `RoomOverlay.cs` | 房间世界标签（绿／红／中性）、定位光柱＋地面脉冲环、I 键房间检视卡（8 项属性） |
| `HouseNavMesh.cs` | 按评估器自己的通行图在运行时烘焙 NavMesh（地板、拒绝跨越的边界、楼梯坡道），NPC 只能走评估器认为能走的地方 |
| `ClientNPC.cs` | 客户 NPC：5 种情绪的表情（嘴＋眉）、头部注视、单跳／摇头、思考气泡、爱心／雨云粒子 |
| `ClientTourDirector.cs` | 参观导演：建 NavMesh、跟随镜头、按距离顺序访问房间并反应、说明缺失项、给结论；Esc 或跳过、恢复相机与楼层 |
| `HouseKit.cs` | 搭建辅助（测试与演示共用）：房间、门窗、家具、屋顶，以及 8 个故事委托的参考解和两层的 Dream House |

**新增（其他位置）**

| 文件 | 职责 |
| --- | --- |
| `Assets/Scripts/ClientBrief/ClientBriefPanel.Commission.cs` | 委托模式需求面板、提交确认框、结果报告卡、弹出动效 |
| `Assets/Scripts/Building/GameUI.Evaluation.cs` | 提交状态机、实时刷新、定位、7 类操作反馈、5 个首次教程、提交 → 参观 → 报告流程 |
| `Assets/Editor/EvaluationDemoMenu.cs` | 菜单 `UIKEA/Evaluation/*`（仅 Play 模式）：一键开关卡、建参考房、建缺床房、提交／确认／跳过等 |
| `Assets/Editor/Tests/ClientEvaluationTests.cs` | 36 个 EditMode 测试 |
| `Assets/Editor/Tests/ClientEvaluationPlayModeTests.cs` | 1 个端到端 Play 测试（真实场景 + NPC NavMesh） |
| `Docs/Screenshots/01–26` | 试玩截图证据 |

**修改（尽量小改动）**
- `ClientBriefPanel.cs`：改成 `partial`。有委托时改走委托面板，关闭旧的手动勾选，新增弹出动效。
- `GameUI.cs`：删除旧的 `RuleChecker` 提交流程，接入评估器、清单可见性与开关音效。
- `GameUI.Milestones.cs`（队友文件，**只改一处**）：“全部达成”提醒改为读取共享评估器，不再调用旧 `RuleChecker`，避免两个评估器结论不一致。
- `BuildManager.cs`：参观或弹窗期间屏蔽建造输入。
- `MissionManager.cs`：`Commit(frozen)` 是唯一发奖路径，加入 `RewardDelta`、`ClientWords`；存档新增 `bestRank` 和 `bestStars`。
- `Brief.cs`：`TypeName` 统一走 `RoomTypes.Name`。
- `WorkshopChallenge.cs`：Workshop 生成结构化规则。
- `StoryCommissions.json`：每个委托追加 `id`、`background`、`style`、`maxFloors`、`requirements` 字段。**8 个委托的数组顺序不变。**
- 家具数据：9 件新家具资产（Bathtub, Bookshelf, Crib, Desk, FloorCushion, Fridge, KitchenCounter, TeaTable, Toilet）；已有家具加 `functionTags`／`styleTags`；Chair 的 `unlockXP` 从 400 改为 0。

---

## 2. 规则与公式

### 2.1 房间识别

- **房间**：一个封闭区域。墙、门、窗都算边界，半墙或开口会让两个区域连成一个。
- **可居住**：每一格都有地板。楼梯井那一格可以没有地板。
- **房型**：区域内满足 `RoomTypes` 的核心家具（如卧室要有床），房型可多重满足，按优先级选主房型。
- **面积**：`格数 × cellSize²`，单位平方米。
- **家具归属**：按旋转后的占地格判断；放在室外的家具不属于任何房间。
- **可达**：在 ¼ 格通行图上从街道洪水填充。
  - 门可穿过；墙、窗、门框两侧不可穿过；家具占用的格不可走。
  - 楼梯从入口格（base − dir）通到上层出口格（base + 2·dir）。出口没有地板或被堵住，就算不可达。

### 2.2 8 项房间属性（0–100）

| 属性 | 计算 |
| --- | --- |
| Comfort | 100 × (家具舒适值合计 + 2 × 成对家具数) ÷ (4 + 0.5 × m²)，成对 = 2.5 m 内的搭配家具 |
| Brightness | (室外窗 45 + 天窗 35 + 灯 25 各自累加) ÷ (m² / 12)；< 35 为“太暗” |
| Privacy | 基础 100；有外门 −30，每多一扇门 −15，穿行房间 −25 |
| Function | 核心家具占 60 分，额外功能家具分剩余 40 分 |
| Accessibility | 从入口可达 100；需上楼才能到 75；不可达 0；拥挤（空地 < 40%）−20 |
| Noise | 本房间噪声源 × 0.5 + 邻房噪声 × 穿透系数（门 0.6／墙 0.25／窗 0.35）+ 临街外墙 × 2；安静房间上限 40 |
| Style | 家具风格标签与客户风格的匹配度；客户没有风格偏好时为“无” |
| Area | 平方米 |

`QualityIndex = (Comfort + Brightness + Privacy + Function + Accessibility + (100 − Noise) [+ Style]) / 6 或 7`

### 2.3 满意度、评级、星级

```
满意度 = Σ 分项实得，分项 = 100 × 权重/总权重 × 完成度
  Must-haves  50 × (Σ权重×完成度 / Σ权重)
  Wishes      20 × 同上
  Room quality 20 × 相关房间 QualityIndex 平均 / 100
  Style        5 × 风格匹配平均（客户有风格时才计入）
  Budget care  5 × clamp01(剩余预算比例 / 15%)，超预算为 0
score  = round(满意度)          // 玩家看到的数字；所有结论都以它为准
passed = 全部 must-have 通过 且 score ≥ 60
rank   = must-have 未全过 ? 无 : S≥90 / A≥80 / B≥70 / C≥60 / D
stars  = passed ? (≥90:3, ≥75:2, ≥60:1) : 0
```

Must-have 是硬条件：分数再高也不能抵消（测试 A03）。

### 2.4 预算与奖励

- **预算语义**：花费必须**严格低于**预算（要有剩余）。等于或高于预算即失败（A14）。
- **XP**：`(预算 − 花费) / 100`。
- **重复提交**只补差额：`RewardDelta(本次剩余, 已发放)`。重复提交、跳过、重播、重玩都不会重复领奖（A17／A19）。

---

## 3. 接口

```csharp
// 唯一评估入口（纯函数，EditMode 可测）
CommissionResult CommissionEvaluator.Evaluate(GridSystem grid, Brief brief, EvaluationConfig cfg = null);
CommissionResult CommissionEvaluator.Evaluate(SpaceAnalysis space, Brief brief, EvaluationConfig cfg = null);
int CommissionEvaluator.StateHash(GridSystem grid);         // 脏检查

// 场景服务
EvaluationService.Ensure();                                  // 单例
CommissionResult EvaluationService.Live { get; }             // 实时结果（节流）
CommissionResult EvaluationService.Refresh();                // 立即重算
CommissionResult EvaluationService.EvaluateForSubmit();     // 强制读取最新状态，返回冻结副本
event Action<CommissionResult, CommissionResult> Changed;   // (旧, 新)

// 提交 / 奖励
void MissionManager.Commit(CommissionResult frozen);        // 唯一发奖路径
static int MissionManager.RewardDelta(int remaining, int alreadyPaid);

// 表现层（只读结果）
ClientTourDirector.Ensure().Play(res, brief, onDone); .Skip(); .Skipped; static Active
RoomOverlay.Instance.Flash(EvalFocus f, bool good);
ClientBriefPanel.ShowCommission / AskSubmit / ShowReport / CloseModal; static ModalOpen
```

提交状态机：`Idle → Confirming →（取消回到 Idle）→ Touring →（跳过或结束）→ Report → Idle`。参观与报告只读取冻结结果，建造编辑不会和验收快照抢状态。

---

## 4. 存档兼容

- `StoryCommissions.json` **不重排**，数组下标仍然是存档 ID（测试 `StoryCatalog` 校验了 8 个委托的顺序和名字）。
- `LevelDef` 新字段全部追加在后面。旧目录或旧存档缺少这些字段时用默认值。没有 `requirements` 的旧 Brief 由 `BriefRules` 从旧字段转换（测试 `LegacyBrief`）。
- 关卡存档 `mission_L*.json` 新增 `bestRank` 和 `bestStars`，旧存档读入为 0，不影响原有 `bestLevelXP`。
- 实时结果不进存档，读档后重新计算，所以重新载入前后的判定一致。
- **持久化范围**：
  - 首次教程用 PlayerPrefs `uikea.eval.tip.0–4`，全局保存。
  - 提交结论只在当前关卡会话里存在；切关时清空（截图 22 验证了不会残留上一委托的结论）。

---

## 5. 设计变更（相对原 TDD）

1. **提交不是终局**：可以反复提交，奖励只补差额，避免玩家怕提交而不敢试。
2. **评级用四舍五入后的 score**：此前出现过面板显示 “90 (A)” 的矛盾（满意度 89.77），已统一。
3. **Chair 的 `unlockXP` 400 → 0，新增 9 件起始家具**：保证 8 个故事委托只用起始家具也能完成（测试 A20 对 8 个委托和 3 个 Workshop 槽位逐一搭出参考解并验证通过）。
4. **NPC 参观用评估器的通行图烘焙 NavMesh**，不用场景碰撞体。这样“NPC 能走到”和“规则判定可达”永远一致（A10）。
5. **VR 下不播放 NPC 参观**（`CanPlay` 返回 false），改用原有 TourCamera 或直接出报告，避免在头显里强行接管相机。
6. **不引入任何外部 AI 服务**，客户台词全部本地模板生成，客户端没有任何 API 密钥。

---

## 6. 验收表 A01–A22

| 编号 | 场景 | 结果 | 证据 |
| --- | --- | --- | --- |
| A01 | 空地提交 | ✅ 不通过，列出具体缺项，不发 XP | 测试 A01；截图 18 |
| A02 | 室外堆家具 | ✅ 不形成房间、不计属性 | 测试 A02 |
| A03 | 缺一间卧室 | ✅ must-have 失败，分数不能抵消 | 测试 A03；截图 01、10 |
| A04 | 移走床 | ✅ 卧室立即失效 | 测试 A04；截图 24a |
| A05 | 拆外墙 | ✅ 区域、面积、需求重算 | 测试 A05 |
| A06 | 带门隔墙／开放客餐厅 | ✅ 带门隔墙分成两个房间；半墙保持开放 | 测试 A06 |
| A07 | 面积阈值前后一格、改 cellSize | ✅ 用平方米，边界正确 | 测试 A07 |
| A08 | 多间同类房、只一间有窗 | ✅ 任一／每一 规则分别判定 | 测试 A08 |
| A09 | 室内窗 vs 室外窗 | ✅ 室内窗不算采光 | 测试 A09 |
| A10 | 楼梯出口堵塞或没有地板 | ✅ 不可达；NPC 不穿墙；两层参考房能上楼 | 测试 A10／A10b／A10c；截图 11 |
| A11 | 孤立建筑无入口 | ✅ 不可达，不满足需求 | 测试 A11 |
| A12 | 家具堵门／旋转家具 | ✅ 入口被堵；按旋转后的占地判断 | 测试 A12／A12b |
| A13 | 行动不便客户卧室在楼上 | ✅ 失败并定位 | 测试 A13 |
| A14 | 成本低于／等于／高于预算 | ✅ 仅“低于”通过 | 测试 A14 |
| A15 | 屋顶只覆盖部分 | ✅ 不算完整覆盖 | 测试 A15 |
| A16 | 补齐后提交 | ✅ 通过；报告与实时清单一致；rank 与 score 一致 | 测试 A16；截图 14、06 |
| A17 | 重复提交／跳过／重播 | ✅ 分数一致，状态恢复，不重复领奖 | 测试 A17_A19；E2E 测试；截图 12、26 |
| A18 | 读档、撤销、切关 | ✅ 撤销后实时清单自动恢复（11/11、94 S）；切关后没有上一委托残留。⚠ 游戏没有“重做”功能，不适用 | 编辑器实测；截图 22 |
| A19 | 重玩提高／降低表现 | ✅ 按差额发奖，降低不扣也不重复发 | 测试 A17_A19；截图 20（+0 XP） |
| A20 | 8 个故事委托 + Workshop | ✅ 只用起始家具都有解，预算可行；Workshop 和自由模式互不污染 | 测试 A20 ×11；截图 18（Workshop）；自由模式显示原样例清单 |
| A21 | 清单打开时用快捷键和 UI | ✅ 委托模式下数字键只切换工具，不能手动伪造勾选；面板上的点击不会穿透到场景（射线检测已验证）；弹窗期间屏蔽建造输入 | 编辑器实测；截图 19 |
| A22 | 分辨率、暂停、VR 切换 | ✅ 1280×720 和 1920×1080 下按钮可用、文字不溢出；参观结束恢复相机和楼层。⚠ **VR 头显未实测**（无硬件） | 截图 15、16、17、19 |

---

## 7. Required／Alpha 对照

| TDD Required | 实现 | 状态 |
| --- | --- | --- |
| 8 种房型、8 项属性 | `RoomTypes`（卧室、浴室、厨房、婴儿房、书房、茶室、餐厅、客厅）；I 键检视卡显示 8 项属性 | ✅ 截图 21；测试 `EightRoomTypes` |
| Satisfaction、Requirements Met、Stars | 面板状态条 + 进度条；报告的分项条和 3 颗星 | ✅ 截图 02、06 |
| Path Following & Path Planning | 运行时 NavMesh + NavMeshAgent，`CalculatePath` 选落脚点 | ✅ 截图 08、11；E2E 测试中 NPC 实际移动 |
| 4 种可见反应 + 表情 | 气泡台词、面部表情（嘴＋眉）、粒子（爱心／雨云）、音效与注视；还有单跳和摇头 | ✅ 截图 09、23 |
| 8 类错误提示 | 缺卧室、面积不足、厨房餐厅不相连、缺浴室、无法上楼、违反无楼梯、卧室无窗、预算失败：每条都有原因、修复建议和定位 | ✅ 测试覆盖；截图 01、13 |
| Objectives Ranking | S/A/B/C/D + 分项明细 | ✅ 截图 06 |
| 11 项高亮 | ① 勾选 ② 取消勾选（刚变化的清单行闪绿／闪红并带左侧色条，截图 28a/28b） ③ 房型标签 ④ 绿红覆盖（标签颜色 + 定位光柱） ⑤ 房型识别闪烁 ⑥ 提交按钮状态（绿／琥珀） ⑦–⑪ 客户 5 种情绪变化（好奇、开心、惊喜、不满、生气） | ✅ 截图 13、14、24b、23 |
| 5 个首次教程 | 阅读需求、发现房间、完成第一项、首次提交、首次参观 | ✅ 一次性提示，PlayerPrefs 记忆 |
| 7 项操作反馈 | 打开或关闭需求（音效 + 弹出动效）、检查房间（检视卡）、提交（确认框 + 音效）、取消（提示 + 音效）、跳过（报告内提示 + 音效）、重播（参观提示） | ✅ 截图 03、21、25、26 |
| 3 类多模态反馈 | 空间音效与客户反应；爱心或雨云粒子（强度随满意度变化）；清单与结果动效（报告逐步揭晓：分项条依次填充、满意度计数、评级落定、星星升调逐颗点亮） | ✅ 截图 27a/27b |
| X/Y 进度 | `MUST-HAVES x/y`、`WISHES x/y` 自动增减 | ✅ |

| Alpha | 状态 |
| --- | --- |
| 粒子发射率随满意度变化 | ✅ 结论阶段爱心强度 = 满意度/60；房间反应强度跟 QualityIndex 走 |
| 客户鼓掌／叹气 | ◐ 用程序化单跳（惊喜）和摇头（生气）代替；没有骨骼动画 |
| 通过后家庭成员入住并寻路 | ✗ 未做 |
| 书架后隐藏茶室 | ✗ 未做 |
| 3 次代码评审 / 3 次依据反馈修订 | 以 fork 上的提交历史与 PR 讨论为准，**本文不代写评审记录** |

---

## 8. 测试与构建结果

- **EditMode**：`ClientEvaluationTests` 36/36 通过。
- **端到端 Play 测试**：`ClientEvaluationPlayModeTests` 1/1 通过，共 37/37。
  - 流程：真实场景，从第 1 关开始，先建缺床房（实时失败），再修复（实时通过），然后提交 → 确认 → NPC 在 NavMesh 上实际行走 → 跳过 → 报告 → 返回建造。
  - 测试中校验了冻结结果、XP 不变和状态机。
  - 这个测试标了 `[Explicit]`：它会写关卡存档。测试会快照并恢复 JSON 存档，但 PlayerPrefs 不恢复，所以要按名字单独运行，最好在项目副本里跑。
- **运行方式**：batchmode `-runTests -testPlatform EditMode -testFilter "ClientEvaluationTests|ClientEvaluationPlayModeTests"`。
- **构建**：macOS Standalone（OSXUniversal）`Build Finished, Result: Success`，0 个编译错误，约 155 MB。启动冒烟 15 秒，日志里没有异常。构建版本没有逐步跑完整委托（完整流程由编辑器试玩和 E2E 测试覆盖）。
- **编辑器 Console**：试玩全程没有来自本模块的错误。

---

## 9. 演示步骤（菜单 `UIKEA/Evaluation/`，需先进入 Play）

> ⚠ 演示菜单会替换当前关卡的地块，关卡自动存档会随之更新。

**成功路径**
1. `Start Level 1 (First Client)` → `Build Reference House` → `Open Brief`：11/11、94 (S)、Submit 变绿。
2. `Submit (opens the confirm dialog)` → `Dialog: Submit`：客户 NPC 进屋参观，出现气泡、爱心和表情。
3. 等它看完（或 `Skip Tour`）→ 报告 ACCEPTED、S、3 星、XP → `Dialog: Collect & next` → 职业结算。

**失败后修复**
1. `Build House Missing The Bed (fail-then-fix)` → 清单立即出现 “Must-have lost: A bedroom”，卧室那条变红。
2. `Locate First Problem`：相机移到问题房间，红色光柱标出位置，并提示修复方法。
3. 提交后 NPC 说 “Where would I sleep?”，报告显示 NOT ACCEPTED YET 和修复列表，不发 XP。
4. `Dialog: Back to build` → `Build Reference House`：清单自动全绿，房间闪烁并播放提示音；再次提交即通过。

**两层房**：`Start Level 4 (Dream House)` → `Build Two-Storey Dream House` → 提交；NPC 会上楼参观。

手动游玩时：Brief 按钮打开清单，点击红色条目定位问题，鼠标指向房间按 I 查看属性，Esc 跳过参观。

---

## 10. 已知问题与限制

- **VR 头显未实测**：VR 下不播放 NPC 参观，弹窗挂了 XR 射线检测器，但都没有在真机上验证。
- **“2 event systems” 警告**：第二个 EventSystem 是 XR Interaction Toolkit 放在 DontDestroyOnLoad 里的 XRUIInputModule，原本就存在，不是本模块引入的。
- **自由模式的旧样例清单**仍保留原来的数字键手动勾选（队友原设计），在自由模式里会和工具快捷键同时响应。委托模式已经关掉了手动勾选。
- 已顺手修复队友 `FeedbackFX.cs` 中尘土粒子的速度曲线模式不一致（每次放置都会报 “Particle Velocity curves must all be in the same mode”），只改两行。
- 游戏本身没有“重做”功能，所以 A18 的重做项不适用。
- 演示菜单和 E2E 测试会写关卡存档（见第 8、9 节）。

## 11. 截图索引（`Docs/Screenshots/`）

| 编号 | 内容 |
| --- | --- |
| 01 / 02 | 清单失败与通过 |
| 03 / 07 | 提交确认（通过与未满足） |
| 04 / 05 / 08 / 09 | NPC 参观 |
| 06 / 10 | 报告：通过与失败 |
| 11 | 两层 Dream House |
| 12 | 重播后不重复发 XP |
| 13 | 定位 |
| 14 | 修复后反馈 |
| 15 / 16 / 17 | 1920×1080 与 1280×720 |
| 18 | Workshop |
| 19 | 弹窗置顶 |
| 20 | 领取与职业结算 |
| 21 | 房间检视卡 |
| 22 | 切关无残留 |
| 23 | 5 种情绪 |
| 24a / 24b | 失效与识别闪烁 |
| 25 | 取消反馈 |
| 26 | 跳过后的报告 |
| 27a / 27b | 报告揭晓动画（中途 / 完成） |
| 28a / 28b | 清单行变化高亮（失效 / 达成） |
