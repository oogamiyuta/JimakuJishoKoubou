' 無料版/有料版の出し分け(無料版ビルド)。
' 無料版: 手動登録した辞書の適用、表記統一ルール、基本チェック
' (禁則/1行文字数/表示時間)、SRT/ASS入出力、1ファイル処理。
' 有料版(BOOTHで販売予定): 辞書の自動育成(修正履歴からの候補学習)、
' チャンネル別辞書パック(切り替え・書き出し/読み込み)、複数ファイル一括処理。
' 有料版の実装はこのリポジトリには含まれず、無料版では案内表示のみ行う。
' 版はビルドで固定され、実行時の切替はない。

Public Enum Edition
    Free = 0
    Pro = 1
End Enum

Public Module EditionGate

    Public ReadOnly Property Current As Edition
        Get
            Return Edition.Free
        End Get
    End Property

    Public ReadOnly Property IsPro As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property DisplayName As String
        Get
            Return "無料版"
        End Get
    End Property

    ' --- 無料版で使えるもの ---
    Public ReadOnly Property CanApplyDictionary As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanCheckSubtitles As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanExportSrt As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanExportAss As Boolean
        Get
            Return True
        End Get
    End Property

    ' --- 有料版のみ(無料版では案内表示だけ) ---
    Public ReadOnly Property CanAutoLearnDictionary As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanUseChannelPacks As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanBatchProcess As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanPreviewDictionaryApply As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanQualityCheck As Boolean
        Get
            Return True
        End Get
    End Property

    Public ReadOnly Property CanExtractProperNouns As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanOneClickRegisterFromDiff As Boolean
        Get
            Return False
        End Get
    End Property

    Public ReadOnly Property CanSegmentPlayback As Boolean
        Get
            Return False
        End Get
    End Property

End Module
