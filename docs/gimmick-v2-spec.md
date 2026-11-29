# ギミック生成器 v2 仕様（Station パターン）

コンポーネント対応検討（docs/components-study.md）第1群の第2弾。Station は「タイプ」ではなくギミックのパターンとして実装した。理由：VRC_Station はコンポーネント単体では動作せず、座席処理を行う Udon プログラムが必須であり、その生成基盤（プログラムアセット作成を含む）はギミック生成器側にあるため。

## パターン

`gimmick <id> on=interact src=<椅子オブジェクト> do=use-station [mobility=mobile|immobilize|vehicle]`

- target は取らない（Station は src 自身に付く）。
- 生成物：src に VRCStation コンポーネント（VRC.SDK3.Components.VRCStation、リフレクションで付与）＋ UdonSharp スクリプト ProtoStationInteract。
- VRCStation の stationEnterPlayerLocation／stationExitPlayerLocation には src 自身の Transform を設定する（公式ドキュメントの「entry and exit point set to itself」に従う）。つまり座る位置は src の足元中心（at= の位置）になる。座面の高さに合わせたい場合は、src のオブジェクト自体を座面の高さに置く（サンプルの chair1 は座面プレート）。
- mobility は任意。未指定ならコンポーネントの既定値。指定時は PlayerMobility 列挙（Mobile／Immobilize／ImmobilizeForVehicle）へ反映する。
- ProtoStationInteract の動作：Interact でローカルプレイヤーを UseStation、着座中にもう一度 Interact すると ExitStation。OnStationEntered／Exited（ローカルプレイヤーのみ）で着座状態を追跡する。通常の離脱（移動／ジャンプ）もコンポーネント既定で可能。
- 同期変数は持たない。Station の占有状態の同期は VRChat 本体が行う。
- Collider は src の既存のもの（配置で生成されたもの）を Interact 範囲として使う。公式ドキュメントによれば、Collider が無い場合は VRChat／ClientSim が読み込み時に trigger の BoxCollider を自動で足す。

## 検証サンプル

配置 `proto-station-room.txt`：cube 4、Total 4、renderers 4、materials 3、外形 W 10.00 × H 1.10 × D 6.00、中心 (5.00, 0.55, 3.00)、Warnings なし。
ギミック `vrc-gimmicks-station.txt` の期待レポート：`g6: interact chair1 -> use-station (ProtoStationInteract + VRCStation)` と `Gimmicks applied: 1`。
ClientSim 確認：chair1 をクリックすると座り、移動／ジャンプで立てること。

## 実機知見（2026-11-29、ClientSim で確認）
- 着座時の視点は src の Transform の向き（forward）に揃う。背もたれは「向きの反対側」に置くのが正しい（サンプル初版は背もたれを +Z 側に置いてしまい、着座すると背もたれの方を向いたため、サンプルを修正した）。椅子を別の方角に向けたい場合は src に rotY を付ける。
- 着座中、視点の水平回転は着座向きを中心に概ね ±90° に制限される。これは Station がプレイヤーのルート回転を固定することによる VRChat／ClientSim の着座時の標準挙動で、生成器側の設定で変えるものではない（通常の VRC_Station でも同じ）。
