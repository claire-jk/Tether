---
name: character-rig
description: Tether 專案的角色匯入與綁骨流程：PSD → 透明背景 PSB → 圖層健檢 → 骨骼/網格/權重（Unity 2D Animation 格式）→ 左「純角色」右「骨骼＋權重」對照動畫。使用者提供角色 PSD/PSB、要匯入新角色、綁骨、調整權重（例如「手肘太軟」「頭髮跟著身體動」），或更新已綁骨角色的美術圖時使用。
---

# 角色匯入與綁骨

原則：**PSB 是產物，原始 PSD 是來源**，要改圖就改 PSD 再重跑。人工決定的只有 `rigspec.json`，其餘都由腳本產生。

## 檔案位置

| 路徑 | 內容 |
|---|---|
| `ArtSource/Characters/<Name>/` | `<Name>.psd`、`<Name>.rigspec.json`（在 Assets 外，Unity 不會匯入） |
| `Assets/Characters/<Name>/` | `<Name>.psb`、`<Name>.rig.json`（主檔名必須相同） |
| `Assets/Editor/CharacterRigApplier.cs` | Unity 選單 **Tether > 角色綁骨 > 套用選取的角色** |

報告與預覽輸出到 scratchpad，不進版控。`<Name>` 用英文。單檔超過 50 MB 時先問使用者再 commit（GitHub 上限 100 MB，本專案沒有 LFS）。

## 準備

```bash
python3 -m venv --system-site-packages ~/.cache/rigenv && ~/.cache/rigenv/bin/pip install -q -r .claude/skills/character-rig/requirements.txt
```

以下 `PY=~/.cache/rigenv/bin/python`、`S=.claude/skills/character-rig/scripts`。
流程有疑慮時可用 `$PY $S/make_test_psd.py DIR` 產生測試角色與範例 rigspec。

## 1–2. 取得 PSD、轉 PSB、確認透明

```bash
$PY $S/psd_to_psb.py <Name>.psd Assets/Characters/<Name>/<Name>.psb --report DIR
```

- 單色背景圖層自動移除；角色與單色底合併在同一層時自動去背。其他圖層帶底色時加 `--matte 圖層名`；背景要保留時用 `--keep-bg`。
- 「整張不透明且非單色」腳本不會動，看圖判斷是場景背景還是角色，不確定就問使用者。
- 不透明度、遮色片、剪裁圖層會烘焙進像素，因為 Unity 會忽略它們。圖層效果與混合模式無法烘焙，只會警告。
- 圖層 ID 會保留，Unity 靠它對應 Sprite；所以美術更新時要改原 PSD，不要重建圖層。

## 3a. 圖層健檢（必須親眼看圖）

讀 `DIR/layers.png`（整體圖有畫布座標格線，左上為原點）與 `report.json`；差異 > 0.2% 時再看 `diff_vs_photoshop.png`。除了腳本的警告，還要確認：

- 會動的部位有沒有各自成層；左右手腳、前後髮、五官
- 被遮住的地方有沒有補畫（肩膀後的身體、頭髮後的臉、大腿根部），沒補的話一轉就露洞
- 關節處兩層是否有重疊

**會影響綁骨的缺失（缺部位、該分沒分、沒補畫）先回報使用者，列出圖層名與建議**；能先做的部分照做。不要自行重畫美術圖。

使用者提供補畫圖（純洋紅 #FF00FF 底）時，用 `scripts/apply_patch.py 原檔.psd patch.json 原檔_patched.psb` 墊到原圖層下方，再拿 `_patched.psb` 當步驟 2 的來源；原圖像素與圖層 ID 不變，範例見 `ArtSource/Characters/Nora/patch/`。武器與手同層需要拆層時，參考 `ArtSource/Characters/Boss/patch/split.py`（手＋武器＋手指前景層，靜止時要和原圖一致）。

## 3b. 綁骨與權重

寫 `ArtSource/Characters/<Name>/<Name>.rigspec.json`。座標是**畫布像素、左上原點、y 向下**，直接從 `layers.png` 的格線讀；需要更準就裁切放大該圖層再看。

```jsonc
{
  "name": "Partner",
  "pixelsPerUnit": 780,          // 角色像素高 ÷ 場景中應有的高度（玩家約 2.16 單位 → Penelope 1690px 用 780）；每張圖解析度不同，不要照抄
  "bones": [                     // 父骨骼要排在前面
    {"name": "hip",   "parent": null,    "head": [300,530], "tail": [300,500]},
    {"name": "spine", "parent": "hip",   "head": [300,500], "tail": [300,410]},
    {"name": "chest", "parent": "spine", "head": [300,410], "tail": [300,320]},
    {"name": "arm_L", "parent": "chest", "head": [230,330], "tail": [160,420], "rom": [-60,20]}  // rom：預覽測試角度，逆時針為正
  ],
  "layers": {                    // 每個可見圖層都要列，或放進 ignore
    "head":  {"bones": ["head"]},                        // 一根 = 剛性，不變形
    "arm":   {"bones": ["arm_L","forearm_L"],            // 多根 = 平滑權重；只列「該」影響它的骨骼
              "stiffness": 1.0,                          // 大 = 關節過渡窄、硬；小 = 寬、軟（常用 0.3–4）
              "grid": 20,                                // 選填：網格間距(px)，彎折不順就調小
              "overrides": [{"circle": [x,y,半徑], "bone": "arm_L", "feather": 15}]}  // 強制指定區域；也可用 "weights": {"a":0.5,"b":0.5}
             // 選填 "regions": [{"poly": [[x,y]...], "bones": ["arm_L"]}]：區域內只考慮這些骨骼，邊界仍平滑（例：軟管貼著袖口卻同一層）
  },
  "ignore": ["sketch"],
  "hidden": ["閉眼"],            // 選填：平常不顯示的圖層；只影響預覽，Unity 內要關掉它的 SpriteRenderer。idle 可加 "blink": {"layer":"閉眼","at":0.7,"len":0.05}
  "idle": {"seconds": 2, "tracks": {"chest": {"rot": [2,0], "y": [3,0]}}}   // [振幅, 相位0–1]
}
```

```bash
$PY $S/build_rig.py Assets/Characters/<Name>/<Name>.psb ArtSource/Characters/<Name>/<Name>.rigspec.json Assets/Characters/<Name>/<Name>.rig.json
```

骨骼 head 放在**旋轉樞紐**（肩窩、手肘中心），不是圖層邊緣。命名用英文、左右用 `_L`/`_R`（角色自身的左右）或 `_F`/`_B`（前／後）；命名一旦有動畫就不要改，AnimationClip 以路徑綁定。
軀幹標準三節 `hip`（骨盆，短）→ `spine`（腹，腰線到肋骨下緣）→ `chest`（胸，比腹短或相近），手臂與頭接 `chest`、腿與下襬接 `hip`；預覽時 `spine`、`chest` 同向一起彎也要檢查。
包著肢體的布（褲管、袖子）不要給它獨立骨骼，直接綁在肢體骨骼上：該圖層用 `"copy"` 照抄底下圖層同位置的權重（兩層完全同步就不會穿模），`seam`／`apex` 把網格從兩管之間剪開，`front` 指定交錯時畫在上面的骨骼，`overrides` 的 `band` 固定腰帶；底下的圖層要在這層之前。底下的肢體加 `"trim": [[x,y]...]`，把折線以上（藏在布裡、不該露出）的網格裁掉；肢體畫得比布寬時，光靠權重同步仍會露邊。兩條腿會交錯時，遠側褲管要拆成獨立圖層（`patch/add_trouser.py`），主圖層用 `"drop": y` 讓出那一塊網格。範例見 Boss 的「身體」。
頭髮、裙襬、披風、尾巴用 2–4 節骨骼鏈；五官與頭飾剛性綁頭。腳本的每個 ⚠ 都要處理或說明。

## 4. 預覽並請使用者確認

```bash
$PY $S/preview.py Assets/Characters/<Name>/<Name>.psb Assets/Characters/<Name>/<Name>.rig.json DIR --spec ArtSource/Characters/<Name>/<Name>.rigspec.json
```

先自己看 `<Name>_poses.png`（每根骨骼最大角度），找：該動沒動、不該動卻動、關節塌陷、露縫。調整 rigspec 重跑到沒有明顯問題，**再**用 SendUserFile 傳 `<Name>_preview.gif`，附上：健檢結果、骨骼清單、你覺得可能要調的地方。只改某部位時用 `--only 骨骼名` 加快。

要用實際動作（走路等）確認權重時，在 rigspec 加 `"clips": {"walk": {"seconds": 0.96, "tracks": {"thigh_R": {"rot": [8 個等距循環關鍵格], "x": [...], "y": [...]}}}}`，再加 `--clip walk --fps 25`（範例見 Penelope）。側面角色兩腿根部若前後錯開，走路時用 `x` 往中間移，否則會跛。這只是預覽，不會產生 Unity AnimationClip。

使用者的回饋對應：

| 說法 | 調整 |
|---|---|
| 關節太軟、像橡皮 | 提高 `stiffness` |
| 折角太硬、有稜角 | 降低 `stiffness`、縮小 `grid` |
| 某處被別的骨骼拉走 | 從該圖層 `bones` 移除，或加 `overrides` |
| 兩個靠近但不相連的部位互相拉扯 | 用 `regions` 限制該區的骨骼 |
| 轉動中心不對 | 移動 `head` |

## 5. 套用到 Unity

雲端可以直接產生結果檔，使用者 pull 後開專案即可，不用按選單：

```bash
$PY $S/unity_export.py <Name> && $PY $S/unity_export.py <Name> --check
```

它寫出 `.psb.meta`、`Animations/*.anim`、`RigSet.asset` 與各自的 `.meta`，沿用既有 GUID；改過 rigspec 或 animspec 並重跑 build_rig.py／anim.py 後要再跑一次。改這支腳本或 `CharacterRigApplier.cs`／`CharacterClipBuilder.cs` 時，用 `Penelope --check`、`Nora --check` 確認仍與 Unity 的輸出相符。限制：用到 `show`（顯示隱藏圖層）的角色（Boss）還不支援，要在 Unity 產生。新角色還要自己把外觀元件接到場景或 Prefab。

在 Unity 手動做的方式：開啟專案讓 PSB 匯入 → 選取 PSB → **Tether > 角色綁骨 > 套用選取的角色**，會覆蓋該 PSB 在 Skinning Editor 的既有綁骨。然後 commit Unity 產生的 `.meta`（綁骨資料存在裡面）。圖集大於 2048 時請使用者把 Max Size 調高，否則會變糊。
預覽確認前不要請使用者做這步。未在 Unity 實測過就要明講。

## 6. 角色動畫

清單、進度與已決定的事在 `ArtSource/Characters/ANIMATIONS.md`。動作寫在 `ArtSource/Characters/<Name>/<Name>.animspec.json`：

```jsonc
{"clips": {"idle": {"seconds": 2.4, "loop": true,
  "tracks": {"hip": {"y": [[0,-5],[0.44,-0.8]]},        // [時間 0–1, 相對靜止姿勢的值]；rot 度（逆時針為正），x/y 像素（畫布方向，y 向上）
             "chest": {"rot": [[0.04,-1.2],[0.48,1]]}},
  "ik": {"foot_R": {"x": [[0,-6]]}, "foot_L": {}}}}}     // 腳釘在靜止位置＋位移（x/y/rot），大腿小腿自動解算，不要再寫它們的 tracks
}
```

```bash
$PY $S/anim.py <Name> --clip idle --preview DIR
```

移動類動作加 `"speed": unit/秒`（檔案最外層要有 `"ground"`：鞋底的畫布 y），預覽會畫出捲動的地面，著地的腳要跟著刻度走；快動作加 `"sample": 60`。每循環地面位移＝speed × pixelsPerUnit × seconds。

走跑的腳用步態目標，不要手寫關鍵格：`"ik": {"foot_R": {"gait": {"phase": 著地相位, "stance": 支撐期比例, "start": 著地 x, "x": 左右腳對齊位移, "pivot": 前腳掌支點, "roll": 支撐期腳掌角度, "swing": 擺動期 [[相位,x,y,度]]}}}`（範例見 Penelope 的 run_back_v3）。支撐期支點隨 `speed` 等速移動，所以不會滑步。
檢查：`$PY $S/anim_debug.py <Name> 動作 --out DIR`（檔案最外層要有 `"soles"`：鞋跟、前腳掌、鞋尖相對腳踝的位置），輸出原速、慢速、實際移動、骨架軌跡四支影片與滑動量；不給 `--out` 只量測。

其他欄位：
- 最外層 `"springs"`：頭髮、裙襬等的慣性 `[頻率Hz, 阻尼比, 風阻, 慣性, 最大角度]`，沒寫 tracks 的骨骼自動計算；跳躍、衝刺用動作的 `"vel": {"x","y"}`（unit/秒）提供風向。
- `"follow": {"hand_L": {"bone": "scythe", "slide": 沿握柄滑動px, "weight": 0–1}}`：另一隻手握住武器。
- `"show": {"閉眼": [[時間,1],[時間,0]]}`：短暫顯示隱藏圖層。
- `"partial": true` 只輸出寫到的骨骼（疊在全身動作上）；`"additive": true` 疊加動作。
- 全部動作的總覽影片：`$PY $S/anim_reel.py <Name> OUT.mp4`（標題取自最外層 `"titles"`）。較久，用背景執行。

輸出 `Assets/Characters/<Name>/<Name>.anims.json` 與預覽（GIF 是原速，MP4 含慢速與骨骼）。先看 `_poses.png` 再傳給使用者。
使用者在 Unity 套用綁骨後，選取 PSB → **Tether > 角色動畫 > 產生選取角色的動畫**，AnimationClip 存在角色資料夾的 `Animations/`；Animator 要放在角色根物件上。在 Unity 手改的曲線會被下次產生覆蓋。
