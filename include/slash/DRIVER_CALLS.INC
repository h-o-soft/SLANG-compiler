; slash RST 38H サービスコール定義（2026-11-14）
; 対象: 共通ゲート識別版3。名称はSLDM_/SLSND_/SLFNC_/SLEMM_へ統一。
; ABI3: ファイル00h–0Fh、管理10h以降。旧ABI2との混在は禁止。
; AILZ80ASM用。多重INCLUDE可（既存SVC/FNCと併用可）。
; このファイルのINCLUDEだけでは実行コード・ワーク領域を生成しない。
;
; 使用例:
;   LD A,SLDM_DEF_KIND_MIDI
;   SLDM SLDM_FIND              ; 種別検索（従来のRST $38 / DB 6）
;   ; Carryを調べ、返されたslot/generationからhandleを作る。
;   ; IY=handle、HL=要求、B=要求長、DE=応答、C=応答容量を準備して
;   SLDM SLDM_REQUEST           ; パケット先頭にSLDM_DEF_MIDI_*等を設定する。
;
; SLDMはレジスタを準備・退避しない。管理部未設置の検査も行わない。
; IX/IYを使うSLANG内では言語側のレジスタ保存規約にも従うこと。
; RST18H(IOCS)/RST28H(実数)は変更しない。RST38Hはslash起動時のカーネル初期化後に使用。
;
; 管理部実行窓4000-5FFFHや対象ドライバの窓にコード/スタック/要求を
; 置かない。バッファの許容範囲は各APIに従う。マクロで制約は緩和されない。

#PRAGMA ONCE
SLDM_DEF_ABI_VERSION EQU 3

; ---- 呼出しマクロ ------------------------------------------------------
SLDM MACRO operation
    RST $38
    DB operation
ENDM

; SOUNDレジスタ入口の直接呼出し。AへSOUND機能番号を設定する。
; 事前にIX=generation、IY上位=slot・下位=0、BC/DE/HL=引数を準備する。
; SOUND_APIルーチンの代替ではない（自動検索・レジスタ退避・4000H窓の
; バッファ退避/コピー戻しは行わない）。その処理が必要なら従来SDKを使う。
SLSND MACRO function
    LD A,function
    RST $38
    DB SLDM_SOUND_CALL
ENDM

 ; レジスタ設定だけのパケット呼出し。B=要求長は呼出し側で設定する。
; handleは4バイトhandleへのポインタを格納したWORD変数（MP_HANDLE等）。
; PUSH/POP・管理部検査・再試行は追加しない。展開先でAF/BC/DE/HL等を使う。
SLDM_PACKET MACRO request, response, capacity, handle
    LD HL,request
    LD DE,response
    LD C,capacity
    LD IY,(handle)
    RST $38
    DB SLDM_REQUEST
ENDM

; ---- 共通管理操作: SLDMに渡す番号 --------------------------------------
; 特記のない管理操作: Carry=1で失敗、HL=エラー。成功HL=0。
; 他の返却レジスタ/破壊レジスタは機能別。HL=0だけで成功判定しない。
; 汎用sBLK/v2画像を登録。HL=画像、DE=長さ → A=slot、IX=登録世代。
SLDM_INSTALL EQU $10
; 登録枠を照会。A=slot → IX=登録世代。登録や利用権の確保はしない。
SLDM_OPEN EQU $11
; ドライバ登録を解除。A=slot、IX=登録世代。使用中なら拒否する。
SLDM_REMOVE EQU $12
; パケット要求。IY=4バイトhandle、HL=要求、B=要求長、DE=応答、C=容量。
; 戻りHL=状態、B=応答長。handle=[slot,世代下位,世代上位,サービス入口番号]。
SLDM_REQUEST EQU $13
; 物理ブロックの所有照会。A=物理番号 → HL=1(所有)/0(非所有)。
SLDM_OWNS_BLOCK EQU $14
; 管理部を解除可能か検査。解除そのものはしない。dmrmが復元・解放を担当。
SLDM_CAN_UNLOAD EQU $15
; 種別検索。A=SLDM_DEF_KIND_* → A=slot、IX=登録世代。
SLDM_FIND EQU $16
; YM2203 SOUND画像を専用プロファイルで登録。HL=画像、DE=長さ。
; 成功A=slot、IX=登録世代。汎用INSTALLと取り違えない。
SLDM_SOUND_INSTALL EQU $17
; SOUNDレジスタ呼出し。A=SLSND_*、IX=世代、IY上位=slot/下位=0。
; BC/DE/HL=機能別引数 → SOUND側の結果。パケットREQUESTとは別入口。
SLDM_SOUND_CALL EQU $18
; SOUNDを1回更新するIRQ内部用入口。通常のアプリから呼ばない。
SLDM_SOUND_TICK EQU $19
; 登録一覧の1枠を取得。A=slot → A=slot、H=kind、L=物理ブロック、
; B=device、C=profile、IX=登録世代。成功HLも非0になり得る。
SLDM_DESCRIBE EQU $1A
; 管理ブロック内の固定配置サービスを登録（ローダー用）。
; EMM: A=3、DE=0、HL=容量10/16。FLOAT: A=0、HL=転送画像、DE=長さ。
SLDM_INSTALL_SERVICE EQU $1B
; 管理部の能力照会 → A=能力形式1、B=登録枠数、C=レコードサイズ、HL=0。
; DE=カーネル版（D=major、E=minor、各unsigned byte）。旧版はDE=0で版照会不可。
; 古い管理部は9401H。現在8枠でも利用側は照会値を使用する。
SLDM_CAPABILITIES EQU $1C
; ---- ドライバ種別: FINDのA。DEVICE/物理ブロック/slot番号とは別物 --------
SLDM_DEF_KIND_FLOAT EQU 0           ; 浮動小数点演算サービス
SLDM_DEF_KIND_MIDI  EQU 1           ; MIDI送信サービス
SLDM_DEF_KIND_SOUND EQU 2           ; 現行YM2203音楽再生サービス
SLDM_DEF_KIND_FILE  EQU 4           ; HOST/SDファイルサービス
SLDM_DEF_KIND_EMM   EQU 3           ; EMM領域の明示的な利用権・転送サービス

; ---- SOUND機能: SLSNDまたはSOUND_APIのAに渡す番号 -------------------
; 詳しい引数は音源SDK/実装を参照。ここでは機能名と用途を一覧化する。
SLSND_VERSION            EQU 0  ; バージョン取得。
SLSND_STATUS             EQU 1  ; 演奏状態取得。
SLSND_STOP               EQU 2  ; BGM演奏停止。
SLSND_DIAGNOSTIC         EQU 3  ; 廃止。9001hを返す。
SLSND_LOAD               EQU 4  ; MSQ曲データのロード。
SLSND_PLAY               EQU 5  ; ロード済みBGMの演奏開始・再演奏。
SLSND_RELEASE            EQU 6  ; 現在曲データを解放。
SLSND_FX_BEGIN           EQU 7  ; 効果音データの構築開始。
SLSND_FX_APPEND          EQU 8  ; 効果音データを追記。
SLSND_FX_COMMIT          EQU 9  ; 効果音データの構築を確定。
SLSND_FX_PLAY            EQU 10 ; 登録済み効果音を再生。
SLSND_FX_STOP            EQU 11 ; 効果音を停止。
SLSND_FX_RELEASE         EQU 12 ; 効果音データを解放。
SLSND_FX_STATUS          EQU 13 ; 効果音の状態取得。
 ; 旧QUEUE(14..18)は廃止。この対応カーネル・ドライバとセットで使用。
SLSND_BANK_BEGIN EQU 14       ; BC=全長 → HL=追加曲ID(1..7)。停止中のみ。
SLSND_BANK_APPEND EQU 15      ; BC=1..32, DE=RAM(6000h以降) → HL=受信済み長。
SLSND_BANK_COMMIT EQU 16      ; 検証・登録を確定 → HL=曲ID。
SLSND_BANK_RELEASE EQU 17     ; BC=ID: ID以降解放。BC=0: 全曲解放。停止中のみ。
SLSND_BANK_PLAY EQU 18        ; BC=ID(0..7)を先頭から演奏。0は従来LOAD曲。
SLSND_PSG_TONE           EQU 19 ; BC=周期1..4095、E=音量0..15。D=1..255で開始。
; CAP_PSG_UPDATE対応時のみD=0で発音中のトーン効果音を途中更新（残時間維持）。
SLSND_PSG_NOISE          EQU 20 ; PSGノイズ効果音を設定・開始。
SLSND_PSG_STOP           EQU 21 ; PSG効果音を停止。
SLSND_PSG_STATUS         EQU 22 ; PSG効果音の状態取得。
SLSND_MONITOR_READ       EQU 23 ; 音源モニター情報を取得。
SLSND_CLOCK_READ         EQU 24 ; 演奏時計を読み出す。BC=16、DE=出力先16バイト。
SLSND_RESOURCE_READ      EQU 25 ; 使用ブロック照会。BC=0本体/1曲先頭/2追加1/3追加2/4予約、統合版5=MIDI本体/6=MIDI曲。HL=物理番号、未取得00FFH。

SLSND_MIDI_MONITOR_SNAPSHOT EQU 28 ; BC=ch(0..15), DE=16B出力、HL=16。状態を一括取得しhitのみ消去。
SLSND_DEF_CAP_MIDI_SNAPSHOT EQU 8
SLSND_DEF_CAP_MIDI_TRANSPORT EQU 16
SLSND_MIDI_MONITOR_READ EQU 27 ; BC=ch*16+項目、HL=値。0音色/1音量/2表現音量/3pan/4pedal/5発音数/6key/7velocity/8ピーク速度（読取りで消去）。
SLSND_DEF_CAP_MIDI_MONITOR EQU 4
SLSND_CAPABILITIES EQU 26     ; バックエンド機能。HL bit0=MSQ、bit1=MIQ1。旧版未対応ならMSQのみ。
; monitor能力bit2/3は現在選択中のMIQ表示に対応。音源の選択はLOAD成功時に更新。
SLSND_DEF_RESOURCE_MIDI_DRIVER EQU 5
SLSND_DEF_RESOURCE_MIDI_SONG EQU 6
; monitor能力bit2/3は現在選択中のMIQ表示に対応。音源の選択はLOAD成功時に更新。
SLSND_DEF_RESOURCE_MIDI_DRIVER EQU 5
SLSND_DEF_RESOURCE_MIDI_SONG EQU 6
SLSND_DEF_CAP_MSQ EQU 1
SLSND_DEF_CAP_MIQ EQU 2
SLDM_DEF_SOUND_PROFILE_YM2203 EQU 1
SLDM_DEF_SOUND_PROFILE_MIDI EQU 2

; ---- MIDI要求: SLDM_REQUESTへ渡すパケットの先頭バイト ---------------
; SLDM SLDM_DEF_MIDI_*とは書かない。要求パケットを構築してDMC SLDM_REQUEST。
; 共通部: opcode, generationLE32, idLE32。応答は32バイトreceipt。
; generation/idは通信セッション用。管理部handleの16bit登録世代とは別物。
SLDM_DEF_MIDI_SEND_BATCH EQU $21   ; 複数のMIDIメッセージを送信キューへ渡す。
SLDM_DEF_MIDI_STATUS     EQU $22   ; 接続・セッション・送信状態を照会する。
SLDM_DEF_MIDI_CANCEL     EQU $23   ; 未送信列を取り消して世代を切り替える。
; CANCEL単体は全発音停止メッセージの送信ではない。停止ヘルパーは別途消音する。

; ---- FLOAT要求（SLFNC_*はパケット内番号、RST直後の番号ではない）: パケット先頭。変換・四則演算と単項数学関数 ---------------
; 要求: opcode, srcFormat, dstFormat, operand(s)。結果はdstFormatの実数。
; SIN/COS、逆ポーランド式一括演算は未実装のため番号を予約しない。
SLFNC_CONVERT EQU $00       ; 実数形式を変換する。
SLFNC_ABS     EQU $01       ; 絶対値。
SLFNC_SIN     EQU $02       ; 正弦。角度はラジアン。
SLFNC_COS     EQU $03       ; 余弦。角度はラジアン。
SLFNC_TAN     EQU $04       ; 正接。角度はラジアン。
SLFNC_LN      EQU $05       ; 自然対数。入力は正数。
SLFNC_EXP     EQU $06       ; eの累乗。
SLFNC_SQRT    EQU $07       ; 平方根。入力は0以上。
SLFNC_ATAN    EQU $0A       ; 逆正接。結果はラジアン。
SLFNC_LOG     EQU $0C       ; 常用対数。入力は正数。
SLFNC_ADD     EQU $20       ; 加算。
SLFNC_SUB     EQU $21       ; 減算（左オペランド - 右オペランド）。
SLFNC_MUL     EQU $22       ; 乗算。
SLFNC_DIV     EQU $23       ; 除算（左オペランド / 右オペランド）。
SLFNC_DEF_FORMAT_SLANG3  EQU 3         ; SLANGの3バイト実数。
SLFNC_DEF_FORMAT_IOCS5   EQU 5         ; IOCSの5バイト実数。
SLFNC_DEF_FORMAT_IOCS8   EQU 8         ; IOCSの8バイト実数。56bit仮数、IEEE64ではない。
SLFNC_DEF_FORMAT_IEEE64  EQU SLFNC_DEF_FORMAT_IOCS8 ; 旧名称との互換。新規にはIOCS8を使う。

; ---- EMM要求（SLEMM_*はパケット内番号、RST直後の番号ではない）: パケット先頭。EMMポート直操作ではなく管理サービス ------
; 共通の要求長B、応答容量C=32。多バイト値はリトルエンディアン。
SLEMM_INFO       EQU $00   ; 容量・利用数・3領域の状態を取得。
SLEMM_CLAIM      EQU $01   ; 領域・非0の所有者IDを指定し、利用権トークンを取得。
SLEMM_RELEASE    EQU $02   ; 領域と16bitトークンで利用権を解放。
SLEMM_INVALIDATE EQU $03   ; 指定領域と重なる利用権を失効。消去/フォーマットではない。
SLEMM_READ       EQU $20   ; EMM → RAMへ1～256バイト転送。
SLEMM_WRITE      EQU $21   ; RAM → EMMへ1～256バイト転送。
; 転送要求: opcode, region, token16, offset24, buffer16, length16。
SLEMM_DEF_REGION_MAIN   EQU 0     ; 00000-9FFFFH、標準640KB。IOCSファイル領域と重なる。
SLEMM_DEF_REGION_EXTRA  EQU 1     ; A0000-FFFFFH、追加384KB。1MB構成のみ。
SLEMM_DEF_REGION_ALL    EQU 2     ; 00000-FFFFFH、全1MB。MAIN/EXTRA双方と競合。

; 定義照合元（src以下の現行ソース）:
; slash/drivers/manager/{LOW_GATE.ASM,MANAGER.ASM}
; slash/drivers/ym2203/engine/API.INC
; slash/drivers/pico/{MIDI.ASM,SHARED.ASM}
; slash/drivers/emm/EMM.ASM、slash/drivers/utility/README.md

; 共通MSQ v0。曲の機能とドライバの能力を混同しない。
SLSND_FORMAT_READ EQU 30 ; L=現在曲の機能フラグ（下記）、H=1:MSQ v0/0:MIQ。バッファを渡さない。
SLSND_DEF_FORMAT_DRUM EQU 1
SLSND_DEF_FORMAT_PSG EQU 2
SLSND_DEF_FORMAT_MIDI EQU 4
SLSND_DEF_FORMAT_YM2203 EQU 8
SLSND_DEF_CAP_MSQ_V0 EQU 32
SLSND_DEF_CAP_MIXED EQU 64

; ---- FILE標準出力（FILE kind4のパケット番号。RST直後の番号ではない） ----
; BEGIN: [op,0epoch32,mode8,dataPtr16,length16,FILE-ID同期先16]、12byte。
; WORK(C000..EFFF)のデータをコピー。STEPは[2,0epoch32]、5byte。
; 9601/CFは継続待ち。完了HL0/B2、応答先頭LE16が処理結果。
SLDM_DEF_FILE_STDOUT_BEGIN EQU 7
SLDM_DEF_FILE_STDOUT_STEP EQU 2
SLDM_DEF_FILE_STDOUT_OPEN EQU 0
SLDM_DEF_FILE_STDOUT_WRITE EQU 1
SLDM_DEF_FILE_STDOUT_FINISH EQU 2
SLDM_DEF_FILE_STDOUT_ABORT EQU 3

; ABI3 common file calls; generated from kernel/abi-v3.json.
; slash共通ファイルサービス。RST38 ABI3用（通常版への切替前）。

SLFS_PATH EQU $00
SLFS_ENUM_OPEN EQU $01
SLFS_ENUM_NEXT EQU $02
SLFS_ENUM_CLOSE EQU $03
SLFS_CANCEL_POLL EQU $04
SLFS_INFO EQU $05
SLFS_MATCH EQU $06
SLFS_ENUM_FEED EQU $07
SLFS_JOIN EQU $08
SLFS_DEF_BACKEND_IOCS EQU 0
SLFS_DEF_BACKEND_HOST EQU 1
SLFS_DEF_BACKEND_SD EQU 2
SLFS_DEF_DIRECTORY EQU 1
SLFS_DEF_WILDCARD EQU 2
SLFS_DEF_DEVICE EQU 4
SLFS_DEF_ABSOLUTE EQU 8
SLFS_DEF_ALLOW_WILD EQU 1
; MATCH は既存仕様の大文字小文字を区別するバイト単位照合。
SLFS_DEF_BAD_ARGUMENT EQU $9A01
SLFS_DEF_BAD_RANGE EQU $9A02
SLFS_DEF_BAD_PATH EQU $9A03
SLFS_DEF_UNAVAILABLE EQU $9A04
SLFS_DEF_BAD_STATE EQU $9A05

; SLFS_INFO の B: 実装済み機能ビット。列挙I/Oはゲート外のアダプタが担当。
SLFS_DEF_CAP_PATH EQU 1
SLFS_DEF_CAP_MATCH EQU 2
SLFS_DEF_CAP_ENUM EQU 4

SLFS_DEF_PENDING EQU $9A06
SLFS_DEF_CAP_JOIN EQU 8

SLFS MACRO operation
 RST $38
 DB operation
ENDM

SLFS_SOURCE EQU 9

; 共通SOURCE: HL=256B context(E000..EF00), C=0, B=以下の操作。
SLFS_DEF_CAP_SOURCE EQU 16
SLFS_DEF_SOURCE_OPEN EQU 0
SLFS_DEF_SOURCE_READ EQU 1
SLFS_DEF_SOURCE_CLOSE EQU 2
SLFS_DEF_SOURCE_CLASSIFY EQU 3
SLFS_DEF_SOURCE_ENUM_OPEN EQU 4
SLFS_DEF_SOURCE_ENUM_NEXT EQU 5
SLFS_DEF_SOURCE_ENUM_CLOSE EQU 6
SLFS_TRIAL_READER EQU SLFS_SOURCE

; SOURCEの生バイト入出力。改行変換は利用側で行う。
SLFS_DEF_CAP_RAW EQU 32
SLFS_DEF_CAP_WRITE EQU 64
; 管理ページ内CRC32補助。FILEドライバ登録前の能力確認に使用。
SLFS_DEF_CAP_CRC32 EQU 128
; 管理ページ内CRC32補助。FILEドライバ登録前の能力確認に使用。
SLFS_DEF_CAP_CRC32 EQU 128
SLFS_DEF_SOURCE_STAT EQU 7
SLFS_DEF_SOURCE_RAW_OPEN EQU 8
SLFS_DEF_SOURCE_RAW_READ EQU 9
SLFS_DEF_SOURCE_SEEK EQU 10
SLFS_DEF_SOURCE_CREATE EQU 11
SLFS_DEF_SOURCE_WRITE EQU 12
SLFS_DEF_SOURCE_COMMIT EQU 13
SLFS_DEF_SOURCE_ABORT EQU 14
; TYPE_POLICY: Picoへ型/名前変換を委譲（slash 0.24共通I/O刷新候補）。
; opaque256 CTX: src ptr@0,dst ptr@2,flags@4,明示kind@5,kind@11,size32@12。
; flags=FROM_HOST1/TO_HOST2/宛先自動名4。既定load/exec@24/26、明示値@20/22。
; 成功時: 正規化済み最終宛先ASCIIZ@32、kind/load/execを更新。
; 元パスは両方とも安定RAM。FILEドライバlocal op7/mode12対応版が必要。
SLFS_DEF_SOURCE_TYPE_POLICY EQU 15
SLFS_DEF_POLICY_FROM_HOST EQU 1
SLFS_DEF_POLICY_TO_HOST EQU 2
SLFS_DEF_POLICY_AUTO_NAME EQU 4

; SOURCE context+30: 主EMM上書きと両立する読込元。0=不明/不可、1=FD/HD/HOST。
SLFS_DEF_SOURCE_MAIN_EMM_SAFE EQU 30

; IOCS一覧: SOURCE, B=16,C=32, HL=KFE context。保存先は呼出元のA000h窓。
SLFS_DEF_SOURCE_IOCS_SNAPSHOT EQU 16

; HOST一覧の分割エントリ: SOURCE B=17,C=0。先頭はsize32を含む9Bヘッダ。
SLFS_DEF_SOURCE_ENUM_FRAGMENT EQU 17
SLFS_DEF_SOURCE_IOCS_REMOVE EQU 18
SLFS_DEF_SOURCE_HOST_DIRECTORY EQU 19

; YM2203拡張。能力を照会し、CarryとHLを確認する。
SLSND_PAUSE EQU 31            ; BGM位置・待ちを保持して消音。独立効果音は継続。
SLSND_RESUME EQU 32           ; 途中再開。共有チャンネルの効果音動作中は9203h。
SLSND_VOLUME_SET EQU 33       ; BC=0..15。15=原音量、0=消音。独立効果音は対象外。
SLSND_VOLUME_GET EQU 34       ; HL=0..15。
SLSND_BANK_INFO EQU 35        ; BC=ID→HL=長さ(未登録0)。BC=FFFFh→追加登録数。
SLSND_DEF_CAP_PAUSE EQU 256
SLSND_DEF_CAP_BGM_VOLUME EQU 512
SLSND_DEF_CAP_FIXED_FX EQU 1024
SLSND_DEF_CAP_BANK EQU 2048
SLSND_DEF_BANK_MAX_ID EQU 7
SLSND_DEF_BANK_MAX_BYTES EQU 23552
SLSND_DEF_BANK_CHUNK EQU 32

SLSND_DEF_CAP_PSG_UPDATE EQU 4096 ; 独立PSG-Aトーン効果音の途中更新。MIQ/混成選択中も照会可能。
SLSND_DEF_PSG_UPDATE_ONLY EQU 0 ; PSG_TONEのDへ指定する更新専用モード。
