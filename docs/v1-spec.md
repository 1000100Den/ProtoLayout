# ProtoLayout v1 仕様：変数と相対配置（2026-11-28 決定）

v1の第1弾は「変数＋相対配置（rel=）」とする（2026-11-28に本人が優先順位を決定）。
目的は、定義を書く際の絶対座標の手計算を減らすこと。v0検証で外形不一致の原因になった
「床・壁の座標計算ミス」を構造的に減らすための機能である。

## 1. 変数

- 定義行：`$名前=式`（`=` の前後に空白可）。例：`$W=10`、`$T = 0.1`
- 名前：英字または `_` で始まり、英数字と `_` が続くもの。大文字・小文字は区別する。
- 使用箇所：数値が来る全ての場所。各成分ごとに式を書ける。
  - 例：`at=$W/2,0,$D/2`、`size=$W+0.2,$H,$T`、`rotY=$A+90`、`r=$R`、`h=$H`、`step=$S,0,0`、`n=$N`
- 式で使えるもの：数値、`$変数`、`+ - * /`、括弧、単項の `-` / `+`。
  空白は式の中に書けない（行は空白でトークン分割されるため）。式は1トークンで書く。
- 変数の右辺にも式を書ける：`$EW=$W/2+$T`。参照できるのは、その行より上で定義した変数だけ。
- 未定義の変数の参照、変数の再定義、0での割り算、式の文法エラーは、全て行番号付きの
  検証エラーとし、1件でもあればシーンは変更されない（v0の検証方式と同じ）。
- 変数定義行はオブジェクトを生成しない。要約レポートの件数にも数えない。

## 2. 相対配置 rel=

- 書き方：通常の行に `rel=<ID>` を追加する。`at=` は「参照先の足元中心からのオフセット」になる。
  - 例：`cube wall_n rel=floor at=0,0,$D/2+0.05 size=$W+0.2,$H,$T mat=wall`
- 参照できるのは、その行より上で定義したオブジェクト（arrayで生成されたコピーも可）。
  未定義・前方参照は検証エラー。
- `at=` を省略した場合はオフセット (0,0,0)、つまり参照先と足元中心が一致する。
- オフセットは参照先のローカル向きで解釈する：参照先の `rotY` でY軸回転してから加える。
  参照先の rotY が 0 ならワールド軸のオフセットと一致する。
- 解決後の絶対座標が生成に使われるため、要約レポート（外形・中心）や
  「y=0より下にはみ出し」の警告は、絶対配置の場合と全く同じ基準で出る。
- rel は連鎖できる（rel先がさらに rel で置かれていてもよい。解決は定義順に行う）。
- 対象種別：cube / cyl / sphere / prefab / human / spawn（array 行自体には付けない）。

## 3. 回帰基準

- 既存の `proto-room.txt`（v0サンプル）は v1 でも無変更で動き、レポートが完全一致すること。
- 新サンプル `proto-room-vars.txt` は、同じ部屋を変数＋relだけで書き直したもの。
  レポートの期待値は v0 と同一：
  cube 10 / human 1 / spawn 1、Total 12、renderers 14、materials 5、
  Overall bounds W 10.20 x H 3.20 x D 6.20、center (5.00, 1.60, 3.00)。
  （ルート名と GENERATED 行のファイル名だけがファイル名に合わせて変わる。）
- 判定基準：数値的に厳密な一致（従来通り）。

## 4. やらないこと（v1第1弾の範囲外）

- 文字列変数、条件分岐、関数、単位付き数値（例：`10cm`）。
- 「壁に沿って」等の関係解決、スナップ、自動整列。
- rel先のサイズを参照する記法（例：`rel=floor:top` のようなアンカー指定）は将来候補とし、本版では入れない。

---

# v1第2弾：グリッド一括配置 grid（2026-11-28 決定）

v1の第2弾はグリッド一括配置とする（2026-11-28に本人が決定）。既存の array（1方向の
等間隔繰り返し）を2方向へ拡張し、柱列・机の並び等の「面で繰り返す」配置を1行で書く。

## 5. grid の文法

- 書き方：`grid <元ID> stepX=dx,dy,dz nx=<列数> stepZ=dx,dy,dz nz=<行数>`
  - 例：`grid pillar stepX=4,0,0 nx=3 stepZ=0,0,3 nz=2`
- 元オブジェクトは、その行より上で定義した cube / cyl / sphere / prefab に限る
  （human / spawn は不可。array と同じ制限）。未定義・前方参照は検証エラー。
- 生成されるコピーは nx × nz セル分で、(列1,行1) は元オブジェクト自身が占める。
  コピーのIDは `<元ID>_g<列>_<行>`（列・行は1始まり）。上記例では
  pillar_g2_1 / pillar_g3_1 / pillar_g1_2 / pillar_g2_2 / pillar_g3_2 の5件が追加され、
  元と合わせて6件になる。
- コピーの位置は、元の解決済み足元中心 ＋ stepX×(列-1) ＋ stepZ×(行-1)。
  元が rel で置かれていても、解決後の絶対座標が基準になる。
- stepX の既定値は (1,0,0)、stepZ の既定値は (0,0,1)。nx / nz は必須で 1 以上。
  安全上限：nx・nz は各100以下、かつ nx×nz は400以下（超過は検証エラー）。
- 数値には変数・式が使える（v1第1弾の仕組みをそのまま使う）。
- grid 行自体に rel は付けられない（array と同じ）。
- 生成されたコピーは通常のオブジェクトとして扱われ、後続の rel / array / grid の参照先にできる。

## 6. grid の回帰基準

- 既存サンプル proto-room.txt / proto-room-vars.txt は無変更で従来通り完全一致すること。
- 新サンプル proto-grid.txt の期待値：
  cube 7 / human 1、Total 8、renderers 9、materials 3、
  Overall bounds W 12.00 x H 3.00 x D 6.00、center (4.00, 1.50, 1.50)、Warningsなし。
  （内訳：床1＋柱の元1＋gridコピー5＝cube 7。柱は x=0,4,8 × z=0,3 の6点。）
- 判定基準：数値的に厳密な一致（従来通り）。

## 7. ProBuilder形状（v1第3弾で追加）

前提：プロジェクトに ProBuilder パッケージ（com.unity.probuilder）が導入されていること。生成器はリフレクション経由で API を呼ぶため、未導入でも生成器自体はコンパイルでき、stairs / door 行だけが検証エラー（行番号付き）になる。API の確認記録は docs/probuilder-api-research.md。

- `stairs <id> at= size=w,h,d steps=n [sides=on|off] [rotY] [mat] [col]`
  - ShapeGenerator.GenerateStair を使用。size は階段全体の外形（幅・総高・奥行）。steps 既定5（1〜200）。sides 既定 on（off では踏面と蹴込みのみ）。
- `door <id> at= size=w,h,d [ledge=f] [leg=f] [rotY] [mat] [col]`
  - ShapeGenerator.GenerateDoor を使用。size.x=全幅、size.y=全高、size.z=奥行。ledge は枠上端から天井までの高さ（既定0.3、0<ledge<size.y）、leg は両側の脚幅（既定0.3、0<leg、leg*2<size.x）。
- どちらも生成後に実メッシュの Renderer.bounds を測り、足元中心（XZ中心・Y最小）が at に一致するよう位置を補正する（形状側のピボット仕様に依存しない）。
- 既定マテリアルは wall。col=on（既定）で MeshCollider を付ける（既にある場合は付けない）。
- array / grid の元にもできる（コピーは通常オブジェクトとして生成される）。
- 生成物には ProBuilderMesh コンポーネントが残るため、卒業（Bake）後も ProBuilder で編集できる。

## 8. 第3弾の検証サンプル（proto-shapes.txt）

床の上に階段とドア枠を置く構成。期待値：

- cube 1 / stairs 1 / door 1、Total 3、renderers 3、materials 2（floor・wall）
- Overall bounds：W 10.00 × H 3.10 × D 6.00、中心 (5.00, 1.55, 3.00)
- Warnings なし
- 内訳：床 x0..10・y0..0.1・z0..6／階段（絶対 at=(2,0.1,1.5)）x1..3・y0.1..1.6・z0..3／ドア（絶対 at=(8,0.1,5.9)）x6.8..9.2・y0.1..3.1・z5.8..6.0

注：階段・ドアの外形が size 通りになることは公式ドキュメントの「size はバウンディングボックス」という記述に基づく前提。実測がずれれば、その対比をもって期待値側か生成側かを切り分ける。

## 9. mirror（対称配置、v2）
- 形式：`mirror <元ID> axis=x|z plane=<座標>`。plane は必須（鏡面の位置を明示する）。
- コピーは1つ、ID は `<元ID>_m`。位置は鏡面で反転（axis=x なら x' = 2*plane − x）、rotY は axis=x で −rotY、axis=z で 180 − rotY。
- 意味は「位置と向きの鏡像」であって形状そのものの反転（左右反転ジオメトリ）ではない。対称プリミティブでは完全な鏡像になり、階段等の非対称形状では「対向配置」として働く。
- 元は cube/cyl/sphere/prefab/stairs/door（human/spawn 不可）。rotX/rotZ を持つ元は不可（傾いた物体の反射は未対応）。rel は不可。前方参照不可。コピーは後続の rel/array/grid/mirror/arc の参照先にできる。

## 10. arc（円弧配置、v2）
- 形式：`arc <元ID> center=x,y,z radius=<m> (step=<deg> | n=<count>) [from=<deg>] [to=<deg>] [face=center|out|tangent|none]`。
- 角度は +Z 方向を 0° とし、位置は center + radius*(sin a, 0, cos a)。コピーの y は center.y。
- step 方式は from から step 刻みで to 以下まで（両端の扱いは grid と同じ上限 400 件）。n 方式は from..to を n 個に等分（両端含む）。
- face：center（中心を向く、既定）＝ rotY a+180／out ＝ a／tangent ＝ a+90／none ＝ 元の rotY を維持。
- コピー ID は `<元ID>_a1 .. _aN`（角度の昇順）。元オブジェクト自体は元の位置に残る（円弧上のコピーとは別）。
- 元の制限は mirror と同じ。rel は不可。

## 11. 回転の拡張（v2）
- 全種別に `rotX=<deg>`／`rotZ=<deg>` を追加。回転はオブジェクトの中心を軸とし、rotY と合成される（Quaternion.Euler(rotX, rotY, rotZ)）。at= は従来通り「回転前の中心を at + (0, size.y/2, 0) に置く」規約のままで、傾斜後の接地は保証しない（レポートの外形と below-floor 警告で確認する）。
- array／grid に `stepRotY=<deg>` を追加。array はコピー c（1始まり）ごとに rotY = 元 rotY + stepRotY*c。grid は列 gx ごとに rotY = 元 rotY + stepRotY*gx（行方向は同じ回転が繰り返される）。

## 12. SDK 修飾キー：pickup / osync / kinematic（v2、配置側コンポーネント対応 第1弾）
- 任意のオブジェクト行（human/spawn/note を除く）に付けられる修飾キー。コピー（array/grid/mirror/arc）は元のキーを継承する。
- `pickup=on`：Rigidbody と VRC_Pickup を付ける。`osync=on`：Rigidbody と VRC_ObjectSync を付ける。`kinematic=on`：その Rigidbody を kinematic にする（既定 off＝重力で落ちる）。
- 前提：VRChat Worlds SDK 入りのプロジェクトでのみ有効（SDK が無い環境では行番号付き検証エラー）。付与はリフレクション経由で、配置生成器自体は SDK 非依存のまま。Collider が無いオブジェクト（sphere 等）には形状に合った Collider を補う。col=off との併用は不可（sphere を除く）。
- レポートに「SDK components:」節が追加され、対象オブジェクトと付いたコンポーネントが列挙される。
- コンポーネントのプロパティ（Pickup の proximity、AutoHold 等）は既定値のまま。キー化は必要になった時点で検討する。
- 実機知見（2026-11-29、ClientSim で確認）：kinematic な Pickup を掴む／離す際、Unity Console に「Setting linear velocity of a kinematic body is not supported.」「Setting angular velocity of a kinematic body is not supported.」という警告が出る。これは VRChat の Pickup が離した瞬間に投げ速度を Rigidbody へ設定しようとして kinematic ボディに拒否されるもので、kinematic な VRC_Pickup 一般の挙動であり生成器の不具合ではない。動作（掴める・落ちない）には影響しない。

## 13. text タイプ（TextMesh Pro、v2、コンポーネント対応 第1群）
- 形式：`text <id> at=x,y,z text="..." [rect=w,h] [fs=<fontSize>] [align=left|center|right] [rotY/rotX/rotZ]`
- 実機で見えるラベル。note（実機に出ない注釈）の補完。文字面は -Z 側から読める（Unity の 3D テキストの既定の向き。+Z 側から読みたい場合は rotY=180 を付ける）、at= は文字面の足元中心、位置は rect の中心が at + (0, rect.h/2, 0)。
- text= はクォートで囲めば空白を含められる（Parse がトークン分割前に抽出する）。クォートなしの1語も可。
- rect は表示領域（m）。既定 (2, 1)。fs 未指定時は自動サイズ調整（領域に収まる最大サイズ、上限は rect の高さ）。fs 指定時は固定フォントサイズ。
- フォントはプロジェクト内の TMP フォントアセットから解決する（LiberationSans SDF を優先）。フォントアセットが無いプロジェクトでは行番号付き検証エラー。付与はリフレクション経由で生成器は TMP 非依存。
- 役割マテリアルは適用しない（TMP フォントのマテリアルを使う）。レポートの distinct materials にはフォントマテリアルが1つ数えられる。
- 生成時に ForceMeshUpdate を呼び、レポートの外形が実際の文字メッシュで測れるようにしている。

## 14. vmirror タイプ（VRC_MirrorReflection、v2、コンポーネント対応 第1群）
- 形式：`vmirror <id> at=x,y,z [size=w,h] [rotY/rotX/rotZ] [col=on]`（配置側の `mirror` コピー操作と名前が衝突するため vmirror とした）
- Quad に Unlit/Texture マテリアル（ミラーは第1マテリアルの _MainTex へ反射を書き込む。公式ドキュメント準拠）を付け、VRC_MirrorReflection を付与する。オブジェクトは Water レイヤーに置く（SDK プレハブの慣例。Water はミラー内に描画されない）。
- at= は鏡面の足元中心、size 既定は (2, 1.5)。解像度等の品質設定はコンポーネント既定のまま。Reflect Layers は全レイヤー（-1）を明示する。
- コライダーは既定で付けない（表面オブジェクト扱い）。col=on で Quad の MeshCollider を残す。
- Worlds SDK が無いプロジェクトでは行番号付き検証エラー。付与はリフレクション経由。
- 鏡面の向き（2026-11-29に ClientSim で確定）：rotY=0 のとき鏡面は -Z 側を向く（-Z 側から反射が見える）。+Z 側に向けたい場合は rotY=180 を付ける。§13 の text と同じ向きの規約。

## 15. Scene Descriptor 連携（spawn のリンク、v2、コンポーネント対応 第1群）
- 配置生成器ウィンドウのボタン「Link Spawns to Scene Descriptor」で実行する（定義ファイルの行ではない。Descriptor はシーンに1つの単体で、生成ルートの冪等モデルの外にあるため）。
- 動作：シーン内の VRC_SceneDescriptor を探し、無ければルート直下に `ProtoSceneDescriptor` というオブジェクトを作って付与する。その Spawns 配列に、現在の定義ファイルの spawn 行（定義順）に対応する生成オブジェクトの Transform を設定する。Spawn Order 等の他の設定には触れない。
- Descriptor は生成ルートの外に置くため、Clear Generated／Bake の対象にならない。Clear すると Spawns の参照先が消える（Missing になる）ので、再 Generate の後に Link を押し直す。
- プレイヤーは spawn オブジェクトの向き（rotY、矢印の向き）に揃って出現する（公式ドキュメント：Spawns は Transform の配列、出現時の向きは Transform の回転に従う）。
- Worlds SDK が無い環境ではボタン押下時にエラーを表示する。付与・設定はリフレクション経由。
- 実機確認（2026-11-29）：コードから VRC_SceneDescriptor を付与した場合も、SDK の仕組みにより VRC_PipelineManager が自動付与される。Link の再実行は冪等（Descriptor は増えず、同じレポートになる）。ClientSim で Spawns[0] の位置・向きでの出現を確認済み。

## 16. csend 修飾キー（VRC Contact Sender、v2、コンポーネント対応 第2群）
- 任意のオブジェクト行（human／spawn を除く）に付ける：`csend=on [ctag=Tag1,Tag2] [cradius=f] [cheight=f]`
- VRCContactSender を付与する。形状は既定で Sphere、cheight= を付けると Capsule（高さ cheight、半径 cradius）。形状の中心はオブジェクトの原点（足元中心）で、コンポーネントの Position オフセットは 0 のまま。
- ctag はカンマ区切りで複数指定可（大文字小文字を区別する。公式ドキュメント準拠）。既定は `ProtoContact`。cradius 既定 0.5、範囲は (0, 3]（公式の上限）。cheight の範囲は (0, 6]。
- ctag=／cradius=／cheight= は csend=on が無いと検証エラー。Worlds SDK が無い環境では csend=on が行番号付き検証エラー。
- レポートの「SDK components:」節には、コンポーネントから読み戻した実測値（tags／shape／radius）を出す。
- Contact Receiver は対象外（アバター側のコンポーネントであり、ワールド側の配置プロトタイピングには Sender が対応する。検討時の判断通り）。

## 17. pedestal タイプ（VRC_AvatarPedestal、v2、コンポーネント対応 第2群）
- 形式：`pedestal <id> at=x,y,z avatar=avtr_... [rotY/rotX/rotZ] [col=on|off]`
- 円柱の台座（半径 0.45m、高さ 0.12m、役割マテリアル prop）の上にアバターを表示する台。生成物は「台座シリンダー（<id>_base）＋ 配置点（<id>_place、台座上面）」の子を持つルートオブジェクトで、ルートに VRC_AvatarPedestal を付与する。
- avatar= はアバターのブループリント ID（avtr_ で始まること。検証エラーで弾く）。Placement には配置点を自動で割り当て、ChangeAvatarsOnUse は true にする。Scale はコンポーネント既定のまま。
- レポートの「SDK components:」節には、読み戻した blueprintId と placement 名を出す。
- インタラクトでアバターに着替える動作は、SDK 例のように SetAvatarUse を呼ぶ Udon が別途必要で、本タイプの範囲外（表示とコンポーネント設定まで）。必要になればギミック側のパターンとして別途検討する。
- Worlds SDK が無いプロジェクトでは行番号付き検証エラー。付与はリフレクション経由。
- 実機知見（2026-11-29）：ClientSim（Play モード）では、実在する公開アバターの ID を設定しても台座にアバター実体は表示されない。対照実験として SDK 純正の AvatarPedestal プレハブ（UdonExampleScene）でも同じ ID で表示されないことを確認したため、これは ClientSim 側の制限であり、生成物は純正プレハブと等価である。アバター表示の確認は実クライアント（Build & Test／アップロードしたワールド）で行う。なお Play 開始には Scene Descriptor の Spawns に有効なスポーンが必須で、表示確認には spawn を含む定義（proto-pedestal-play.txt）＋ Link の押し直しが必要。

## 18. prefab の col=（v2 修正、2026-12-02）

- prefab 行でも col= が生成時に効くようになった（従来は生成時に無視され、検証でのみ読まれる非対称があった。本人の選択 (c) による修正）。
- col=off：インスタンスの階層内（子孫すべて）の Collider を全て除去する。プレハブは子オブジェクトに Collider を持つことがあるため、ルートだけでなく階層全体が対象。
- col=on（既定）：元プレハブの Collider 構成をそのまま保持する。Collider が無いプレハブに追加はしない（pickup/osync 併用時は、従来通り ApplySdkModifiers がルートへ BoxCollider を補う）。
- array/grid/mirror/arc のコピーは元行の col= を継承するため、コピーの prefab にも同じ規則が適用される（コピーは BuildObject 経由で再生成される）。
