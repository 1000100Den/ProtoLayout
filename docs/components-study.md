# VRChat ワールドコンポーネント対応検討（2026-11-29）

対象：公式ドキュメント「Scene Components」ページ（https://creators.vrchat.com/worlds/components/ ）に載る全20コンポーネント。
前提：現行 ProtoLayout が付与している SDK コンポーネントは無い（配置の spawn はマーカーのみ。Object Sync はギミック最小試作で「使わない」と決定済みだが、それはギミックの状態同期方式の話であり、配置側の transform 同期とは別問題としてここでは改めて評価する）。よって全20件が検討対象。

## 設計上の論点（全件共通）

- **付与の担当**：配置生成器は「SDK 非依存」が設計の柱。ただし ProBuilder 形状で採ったリフレクション方式（未導入環境ではその行だけ検証エラー、生成器自体はコンパイル可）を SDK コンポーネントにも適用すれば、配置生成器の中で完結でき、利用者の操作も Generate 1回のままになる。推奨はこの方式。
- **対応の形**は3種：①新タイプ（そのものが目的なオブジェクト）、②修飾キー（既存オブジェクトへの付加）、③見送り／対象外。

## 個別評価

### 第1群：対応価値が高い

| コンポーネント | 形 | 優先度 | 備考 |
|---|---|---|---|
| VRC_Pickup | 修飾 `pickup=on` | 高 | 「持てる小物」はプロトタイプ頻出。Collider 前提、Rigidbody と ObjectSync をどう自動で揃えるかが設計点 |
| VRC_ObjectSync | 修飾 `osync=on` | 高 | Pickup とセットで意味を持つ。物理同期には Rigidbody が必要 |
| VRC_Station | 新タイプ `station` | 高 | 座席。Enter/Exit 位置は自 Transform で既定可、キーは最小限で足りる |
| TextMesh Pro | 新タイプ `text` | 高 | 実機で見えるラベル。現行 note は実機に出ないため補完関係。課題はフォントアセット解決（TMP 既定フォント参照が現実的）と文字列のクォート（note で対応済みの仕組みを流用） |
| VRC_MirrorReflection | 新タイプ（命名は `vmirror` 等） | 高 | 鏡はワールドの定番。配置DSLの mirror（対称配置）と名前が衝突するためタイプ名の検討が必要。プロパティは既定で足りる |
| VRC_SceneDescriptor | 専用ステップ | 高 | ワールド必須。既存 spawn タイプと紐付け、Spawns 配列へ登録する形が自然。ただし「ルート配下に冪等生成」のモデルから外れる単一オブジェクト管理になるため、配置生成器の通常フローとは分けて扱う |

### 第2群：対応可能、需要次第

| コンポーネント | 形 | 優先度 | 備考 |
|---|---|---|---|
| VRC_PortalMarker | 新タイプ `portal` | 中 | 遷移先は World ID プロパティ `roomId`。`world=` キーで ID または home/hub を指定 |
| VRC_AvatarPedestal | 新タイプ `pedestal` | 中 | `avatar=` キーで blueprintId。ID 未定でも仮置きは可能 |
| VRC Billboard | 修飾 `billboard=on` | 中 | text タイプと組み合わせると効果的 |
| VRC Contact Sender | 修飾またはギミック側 | 中 | タグ指定でアバター側 Receiver（別プロジェクトで実証済みの経路）やワールド内 Receiver へ信号を送れる。ギミックDSLのトリガー拡張と合わせて設計するのがよい |

### 第3群：見送り／対象外

| コンポーネント | 判定 | 理由 |
|---|---|---|
| VRC_PlacementZone | 見送り | ユーザーポータル等の配置制限。プロトタイプ用途が限定的 |
| VRC_SpatialAudioSource | 見送り | AudioSource と一体のもの。見送り中の play-audio と同時に対応するのが自然 |
| VRC_UIShape | 見送り | UI Canvas 構築そのものが別領域 |
| VRC Contact Receiver | 見送り | 主用途は Animator パラメータ駆動で、受け手の Animator が別途必要。ワールド内では Sender の方が扱いやすい |
| VRC Phys Bone / Collider / Root | 見送り | 揺れ物の二次物理。3件セットでパラメータが多く、プロトタイプ需要は限定的 |
| VRC Constraints | 見送り | 追従の宣言は配置と相性はあるが種類・設定が多く需要が低い。必要なら Parent Constraint 単体から |
| VRC Camera Dolly | 対象外 | 3コンポーネントの階層＋Collect 操作＋Udon からの Import() が必要で、ClientSim 非対応。空間の素早い確認という目的と距離がある |
| VRC Velocity Tracker | 対象外 | 単体では何も起きず、Udon から速度を読む用途のみ。ギミック語彙に速度条件が出てきたら再検討 |

## 推奨する実装順

1. Pickup＋ObjectSync（修飾キー、セットで設計）
2. Station（新タイプ）
3. TextMesh Pro（新タイプ text）
4. MirrorReflection（新タイプ、命名決定が先）
5. SceneDescriptor＋spawn 連携（専用ステップとして別途設計）
