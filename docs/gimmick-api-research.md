# ギミック生成器：UdonSharp エディタ配線API調査（2026-11-28、一次情報で確認）

## 出典
- VRChat公式 Creator Docs「Editor Scripting | UdonSharp」
  https://creators.vrchat.com/worlds/udon/udonsharp/editorscripting/
- UdonSharp公式（vrchat-community/UdonSharp / udonsharp.docs.vrchat.com）

## 確認できたこと
- エディタスクリプトから UdonSharpBehaviour を付ける正規の方法は、対象 GameObject への `AddUdonSharpComponent<T>()` 拡張メソッド、Undo 対応版は `UdonSharpUndo.AddComponent<T>(gameObject)`。
- 既存の取得は `GetUdonSharpComponent<T>()` 等の拡張メソッド。プロキシ（C#版コンポーネント）に対してフィールドを変更し、`ApplyProxyModifications()` で実体（UdonBehaviour）へ反映する。取得時に自動で最新化されるが、保持した参照は `UpdateProxy()` で更新する。
- プロキシは実体と同じ GameObject 上に無効化状態で存在し、シーン保存・ビルドには含まれない。
- 破棄は `UdonSharpEditorUtility.DestroyImmediate()` を使う。
- U# スクリプトファイルは対応する UdonSharpProgramAsset と1対1で結びつく必要がある（スクリプト作成時に自動生成されるのが通常経路）。
- 同期の作法（UdonSharp標準）：`[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]`、`[UdonSynced]` フィールド、変更時は `Networking.SetOwner(Networking.LocalPlayer, gameObject)` → 値変更 → `RequestSerialization()`、受信側は `OnDeserialization()` で反映する。

## 設計判断
- 配置生成器と同様に**リフレクション経由**で呼ぶ。生成器本体は SDK 非依存を保ち、SDK のないプロジェクトではギミック生成だけが「UdonSharp が必要」という検証エラーになる。
- 呼び出しは名前ベースで探索する（UdonSharpUndo.AddComponent のジェネリックを MakeGenericMethod で具体化、ApplyProxyModifications は静的メソッドを全アセンブリから探索）。SDK 3.10.6 で実在確認できない場合は検証時のレポートで切り分ける。
- UdonSharp スクリプト（ProtoToggleInteract.cs）はリポジトリに .cs として同梱しない（SDK のないプロジェクトでコンパイルエラーになるため）。生成器がテンプレート文字列を保持し、初回 Apply 時に `Assets/ProtoLayout/Udon/ProtoToggleInteract.cs` へ書き出してから、コンパイル完了後の再 Apply で配線する2段階フローにする。
- toggle の対象は src と分ける（src=interact を受けるスイッチ側オブジェクト、target=表示切替される側）。target 自身を src にすると、消した瞬間に Interact を受けられなくなり戻せなくなるため、この分離が最小パターンの成立条件になる。

## 追記（2026-11-28、実機確認で判明した不足）
- 症状：生成器が書き出した .cs に対して AddUdonSharpComponent でプロキシは付いたが、Udon Behaviour の Program Source が空で、Target も入らず、選択時に「Unable to find valid U# program asset associated with script 'switch1 (ProtoToggleInteract)'」＋ NullReferenceException が出た。
- 原因：**ディスクへ直接書いた .cs には UdonSharpProgramAsset が自動生成されない**（生成されるのは Assets > Create > U# Script のフローだけ）。プログラムアセットは「スクリプトと同一フォルダ・同一ベース名・sourceCsScript にスクリプトを設定」が対の規則。
- 対処（生成器 v0.1）：生成器自身がプログラムアセットを作成する（AssetDatabase で既存を検索し、無ければ `Assets/ProtoLayout/Udon/ProtoToggleInteract.asset` を作って sourceCsScript をリンク）。作成した回はそこで止め、コンパイル後の再 Apply で配線する（フローは3段階に拡張）。また、Program Source が空の既存ビヘイビアが残っている場合は、公式の DestroyImmediate で破棄してから付け直す回復処理を入れた。
