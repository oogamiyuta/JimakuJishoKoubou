Imports System.IO
Imports System.Text

''' <summary>
''' 自動検証(無料版)。辞書適用、チェック(禁則/行長/表示時間)、
''' SRT/ASS往復、異常入力(壊れた字幕・空ファイル・時刻逆転)、
''' 設定と辞書の保存往復を確認し、架空のサンプル字幕を生成する。
''' </summary>
Public Module SelfTestRunner

    Private _passed As Integer
    Private _failed As Integer
    Private ReadOnly _log As New StringBuilder()

    Public Function Run(outputDir As String) As Integer
        _passed = 0
        _failed = 0
        _log.Clear()
        Directory.CreateDirectory(outputDir)

        TestTime()
        TestSrtParse()
        TestAssParse()
        TestRoundTrip()
        TestDictionary()
        TestDictionaryPreview()
        TestNotation()
        TestChecker()
        TestQualityCheck()
        TestEditionGates()
        TestSettingsRoundTrip(outputDir)
        TestSamples(outputDir)

        Dim summary = $"selftest: {_passed} passed, {_failed} failed"
        _log.AppendLine(summary)
        Console.WriteLine(_log.ToString())
        File.WriteAllText(Path.Combine(outputDir, "selftest-report.txt"),
                          _log.ToString(), New UTF8Encoding(False))
        Return If(_failed = 0, 0, 1)
    End Function

    Private Sub Check(name As String, condition As Boolean, Optional detail As String = "")
        If condition Then
            _passed += 1
            _log.AppendLine($"PASS {name}")
        Else
            _failed += 1
            _log.AppendLine($"FAIL {name} {detail}")
        End If
    End Sub

    Private Sub CheckEqual(name As String, expected As String, actual As String)
        Check(name, String.Equals(expected, actual, StringComparison.Ordinal),
              $"(expected=[{expected}] actual=[{actual}])")
    End Sub

    Private Function Cue(startMs As Long, endMs As Long, text As String) As SubtitleCue
        Return New SubtitleCue With {.StartMs = startMs, .EndMs = endMs, .Text = text}
    End Function

    Private Function DocOf(ParamArray cues As SubtitleCue()) As SubtitleDocument
        Dim doc As New SubtitleDocument()
        doc.Cues.AddRange(cues)
        doc.Renumber()
        Return doc
    End Function

    ' ---------- 時刻 ----------

    Private Sub TestTime()
        Check("time SRT解析", SubtitleIO.ParseTimestamp("01:02:03,456").GetValueOrDefault() = 3723456L)
        Check("time ASS解析", SubtitleIO.ParseTimestamp("1:02:03.45").GetValueOrDefault() = 3723450L)
        Check("time 分秒のみ", SubtitleIO.ParseTimestamp("02:03,500").GetValueOrDefault() = 123500L)
        Check("time 不正はNothing", Not SubtitleIO.ParseTimestamp("abc").HasValue)
        Check("time 60秒は不正", Not SubtitleIO.ParseTimestamp("00:00:60,000").HasValue)
        CheckEqual("time SRT整形", "01:02:03,456", SubtitleIO.FormatSrtTime(3723456))
        CheckEqual("time ASS整形", "1:02:03.45", SubtitleIO.FormatAssTime(3723456))
        CheckEqual("time 負数は0", "00:00:00,000", SubtitleIO.FormatSrtTime(-100))
        Check("time 往復", SubtitleIO.ParseTimestamp(SubtitleIO.FormatSrtTime(3723456)).GetValueOrDefault() = 3723456L)
    End Sub

    ' ---------- SRT読み込み ----------

    Private Sub TestSrtParse()
        Dim srt = "1" & vbCrLf & "00:00:01,000 --> 00:00:04,000" & vbCrLf & "こんばんは" & vbCrLf & vbCrLf &
                  "2" & vbCrLf & "00:00:04,500 --> 00:00:07,000" & vbCrLf & "1行目" & vbCrLf & "2行目" & vbCrLf
        Dim r = SubtitleIO.ParseSrt(srt)
        Check("srt 2件読める", r.Document.Cues.Count = 2)
        CheckEqual("srt 本文", "こんばんは", r.Document.Cues(0).Text)
        CheckEqual("srt 複数行", "1行目" & vbLf & "2行目", r.Document.Cues(1).Text)
        Check("srt 時刻", r.Document.Cues(1).StartMs = 4500L AndAlso r.Document.Cues(1).EndMs = 7000L)

        Dim noIndex = SubtitleIO.ParseSrt("00:00:01,000 --> 00:00:02,000" & vbLf & "番号なし")
        Check("srt 番号なしでも読める", noIndex.Document.Cues.Count = 1)

        Dim html = SubtitleIO.ParseSrt("1" & vbLf & "00:00:01,000 --> 00:00:02,000" & vbLf & "<i>斜体</i>です")
        CheckEqual("srt HTMLタグ除去", "斜体です", html.Document.Cues(0).Text)

        Dim bom = SubtitleIO.ParseSrt(ChrW(&HFEFF) & srt)
        Check("srt BOM付き", bom.Document.Cues.Count = 2)

        Dim empty = SubtitleIO.ParseSrt("")
        Check("srt 空ファイルは0件+警告", empty.Document.Cues.Count = 0 AndAlso empty.HasWarnings)
        Dim blank = SubtitleIO.ParseSrt("   " & vbLf & vbLf)
        Check("srt 空白のみは0件+警告", blank.Document.Cues.Count = 0 AndAlso blank.HasWarnings)

        Dim broken = SubtitleIO.ParseSrt(
            "これは字幕ではない文章です" & vbLf & vbLf &
            "1" & vbLf & "00:00:01,000 --> 00:00:02,000" & vbLf & "読める字幕" & vbLf & vbLf &
            "2" & vbLf & "時刻が壊れている" & vbLf & "読めない字幕")
        Check("srt 壊れたブロックは読み飛ばす", broken.Document.Cues.Count = 1 AndAlso broken.Warnings.Count >= 2,
              $"(cues={broken.Document.Cues.Count} warnings={broken.Warnings.Count})")

        Dim reversed = SubtitleIO.ParseSrt("1" & vbLf & "00:00:05,000 --> 00:00:02,000" & vbLf & "逆転")
        Check("srt 時刻逆転は警告付きで保持",
              reversed.Document.Cues.Count = 1 AndAlso reversed.HasWarnings)
    End Sub

    ' ---------- ASS読み込み ----------

    Private Sub TestAssParse()
        Dim ass = "[Script Info]" & vbLf & "Title: テスト" & vbLf & vbLf &
                  "[Events]" & vbLf &
                  "Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text" & vbLf &
                  "Dialogue: 0,0:00:01.00,0:00:04.00,Default,,0,0,0,,{\pos(960,900)}こんばんは\N2行目" & vbLf &
                  "Comment: 0,0:00:05.00,0:00:06.00,Default,,0,0,0,,コメントは無視" & vbLf &
                  "Dialogue: 0,壊れた時刻,0:00:08.00,Default,,0,0,0,,読めない"
        Dim r = SubtitleIO.ParseAss(ass)
        Check("ass 1件読める(コメントと壊れた行を除く)", r.Document.Cues.Count = 1,
              $"(cues={r.Document.Cues.Count})")
        CheckEqual("ass タイトル", "テスト", r.Document.Title)
        CheckEqual("ass 制御タグ除去と改行", "こんばんは" & vbLf & "2行目", r.Document.Cues(0).Text)
        Check("ass 警告あり", r.HasWarnings)

        Dim empty = SubtitleIO.ParseAss("")
        Check("ass 空ファイルは0件+警告", empty.Document.Cues.Count = 0 AndAlso empty.HasWarnings)
        Dim noEvents = SubtitleIO.ParseAss("[Script Info]" & vbLf & "Title: x")
        Check("ass Eventsなしは0件+警告", noEvents.Document.Cues.Count = 0 AndAlso noEvents.HasWarnings)
    End Sub

    ' ---------- 往復 ----------

    Private Sub TestRoundTrip()
        Dim doc = DocOf(
            Cue(1000, 4000, "こんばんは"),
            Cue(4500, 7250, "1行目" & vbLf & "2行目、カンマ入り"),
            Cue(3723000, 3726500, "1時間超え"))
        doc.Title = "往復テスト"

        Dim srtBack = SubtitleIO.ParseSrt(SubtitleIO.ToSrt(doc)).Document
        Check("srt往復 件数", srtBack.Cues.Count = 3)
        Check("srt往復 本文と時刻",
              srtBack.Cues(1).Text = doc.Cues(1).Text AndAlso
              srtBack.Cues(2).StartMs = 3723000L AndAlso srtBack.Cues(2).EndMs = 3726500L)

        Dim assText = SubtitleIO.ToAss(doc)
        Check("ass書き出し スタイルとDialogue", assText.Contains("Style: Default") AndAlso
              assText.Contains("Dialogue: 0,0:00:01.00,0:00:04.00,Default"))
        Dim assBack = SubtitleIO.ParseAss(assText).Document
        Check("ass往復 件数", assBack.Cues.Count = 3)
        Check("ass往復 本文(カンマ含む)と時刻",
              assBack.Cues(1).Text = doc.Cues(1).Text AndAlso
              assBack.Cues(1).StartMs = 4500L AndAlso assBack.Cues(1).EndMs = 7250L)
        CheckEqual("ass往復 タイトル", "往復テスト", assBack.Title)
    End Sub

    ' ---------- 辞書 ----------

    Private Sub TestDictionary()
        Dim entries = New List(Of DictionaryEntry) From {
            New DictionaryEntry With {.Wrong = "ほしくずクエスト", .Correct = "星屑クエスト"},
            New DictionaryEntry With {.Wrong = "るなりあ", .Correct = "ルナリア"},
            New DictionaryEntry With {.Wrong = "", .Correct = "空は無効"},
            New DictionaryEntry With {.Wrong = "同じ", .Correct = "同じ"}}
        Dim doc = DocOf(Cue(0, 3000, "ほしくずクエストで、るなりあに会う。ほしくずクエスト最高"))
        Dim report = DictionaryEngine.ApplyToDocument(doc, entries)
        CheckEqual("辞書 一括置換", "星屑クエストで、ルナリアに会う。星屑クエスト最高", doc.Cues(0).Text)
        Check("辞書 置換回数", report.TotalReplacements = 3 AndAlso report.ChangedCues = 1,
              $"(total={report.TotalReplacements})")
        Check("辞書 語別回数", report.CountsByWrong("ほしくずクエスト") = 2)

        ' 長い誤変換を優先する
        Dim priority = New List(Of DictionaryEntry) From {
            New DictionaryEntry With {.Wrong = "星屑", .Correct = "ほしくず"},
            New DictionaryEntry With {.Wrong = "星屑クエスト", .Correct = "星屑クエスト2"}}
        CheckEqual("辞書 長い語を優先", "星屑クエスト2",
                   DictionaryEngine.ApplyToText("星屑クエスト", priority))

        ' 連鎖置換しない(A→B、B→C でもAはB止まり)
        Dim chain = New List(Of DictionaryEntry) From {
            New DictionaryEntry With {.Wrong = "あ", .Correct = "い"},
            New DictionaryEntry With {.Wrong = "い", .Correct = "う"}}
        CheckEqual("辞書 連鎖置換しない", "いう",
                   DictionaryEngine.ApplyToText("あい", chain))

        ' 英数字だけの語は単語境界を見る
        Dim ascii = New List(Of DictionaryEntry) From {
            New DictionaryEntry With {.Wrong = "AI", .Correct = "エーアイ"}}
        CheckEqual("辞書 英単語境界", "SAIとエーアイと",
                   DictionaryEngine.ApplyToText("SAIとAIと", ascii))

        ' 重複する誤変換は先勝ち
        Dim dup = New List(Of DictionaryEntry) From {
            New DictionaryEntry With {.Wrong = "x", .Correct = "先"},
            New DictionaryEntry With {.Wrong = "x", .Correct = "後"}}
        CheckEqual("辞書 重複は先勝ち", "先", DictionaryEngine.ApplyToText("x", dup))
        CheckEqual("辞書 空辞書はそのまま", "そのまま",
                   DictionaryEngine.ApplyToText("そのまま", New List(Of DictionaryEntry)))
    End Sub

    ' ---------- 表記統一 ----------

    Private Sub TestNotation()
        Dim rules As New NotationRules()
        CheckEqual("表記 全角英数字→半角", "LV12になった",
                   DictionaryEngine.ApplyNotationToText("ＬＶ１２になった", rules))
        CheckEqual("表記 行頭行末空白除去", "本文",
                   DictionaryEngine.ApplyNotationToText("　 本文  ", rules))
        CheckEqual("表記 連続空白を1つに", "a b",
                   DictionaryEngine.ApplyNotationToText("a  　 b", rules))
        CheckEqual("表記 全角!は既定で残す", "すごい！",
                   DictionaryEngine.ApplyNotationToText("すごい！", rules))
        rules.FullwidthExclamationToHalf = True
        CheckEqual("表記 全角!→半角(ON時)", "すごい!本当?",
                   DictionaryEngine.ApplyNotationToText("すごい！本当？", rules))
    End Sub

    ' ---------- チェック ----------

    Private Function Kinds(doc As SubtitleDocument, Optional options As CheckOptions = Nothing) As List(Of CheckIssueKind)
        Return SubtitleChecker.Check(doc, options).Select(Function(i) i.Kind).ToList()
    End Function

    Private Sub TestChecker()
        Check("check 行頭禁則", Kinds(DocOf(Cue(0, 3000, "、これは禁則"))).Contains(CheckIssueKind.KinsokuLineStart))
        Check("check 行頭禁則(小書き)", Kinds(DocOf(Cue(0, 3000, "ゃばい"))).Contains(CheckIssueKind.KinsokuLineStart))
        Check("check 行末禁則", Kinds(DocOf(Cue(0, 3000, "彼は言った「"))).Contains(CheckIssueKind.KinsokuLineEnd))
        Check("check 行長超過", Kinds(DocOf(Cue(0, 5000, New String("あ"c, 21)))).Contains(CheckIssueKind.LineTooLong))
        Check("check 行長ちょうどはOK", Not Kinds(DocOf(Cue(0, 5000, New String("あ"c, 20)))).Contains(CheckIssueKind.LineTooLong))
        Check("check 行数超過", Kinds(DocOf(Cue(0, 5000, "1" & vbLf & "2" & vbLf & "3"))).Contains(CheckIssueKind.TooManyLines))
        Check("check 表示時間短い", Kinds(DocOf(Cue(0, 500, "短い"))).Contains(CheckIssueKind.DurationTooShort))
        Check("check 表示時間長い", Kinds(DocOf(Cue(0, 9000, "長い"))).Contains(CheckIssueKind.DurationTooLong))
        Check("check 文字/秒超過", Kinds(DocOf(Cue(0, 1000, New String("あ"c, 20)))).Contains(CheckIssueKind.CharsPerSecond))
        Check("check 時刻逆転", Kinds(DocOf(Cue(5000, 2000, "逆転"))).Contains(CheckIssueKind.ReversedTime))
        Check("check 重なり", Kinds(DocOf(Cue(0, 3000, "前"), Cue(2500, 5000, "後"))).Contains(CheckIssueKind.Overlap))
        Check("check 順序逆転", Kinds(DocOf(Cue(5000, 8000, "後"), Cue(1000, 3000, "前"))).Contains(CheckIssueKind.OutOfOrder))
        Check("check 空本文", Kinds(DocOf(Cue(0, 3000, "  "))).Contains(CheckIssueKind.EmptyText))
        Dim clean = DocOf(Cue(0, 3000, "こんばんは、星空ミントです"),
                          Cue(3500, 6500, "今日も星屑クエストを進めます"))
        Check("check 正常な字幕は指摘なし", SubtitleChecker.Check(clean).Count = 0,
              $"({String.Join(" / ", SubtitleChecker.Check(clean))})")
    End Sub


    ' ---------- 辞書プレビュー(decision65) ----------

    Private Sub TestDictionaryPreview()
        Dim entries = New List(Of DictionaryEntry) From {
            New DictionaryEntry With {.Wrong = "ほしくずクエスト", .Correct = "星屑クエスト"},
            New DictionaryEntry With {.Wrong = "るなりあ", .Correct = "ルナリア"}}
        Dim doc = DocOf(Cue(0, 3000, "ほしくずクエスト開始"),
                        Cue(3500, 6500, "るなりあとほしくずクエスト"),
                        Cue(7000, 10000, "変わらない文"))
        Dim preview = DictionaryEngine.BuildPreview(doc, entries)
        Check("preview 変わる字幕だけ出る", preview.Items.Count = 2,
              $"(items={preview.Items.Count})")
        Check("preview 文書はまだ書き換わらない",
              doc.Cues(0).Text = "ほしくずクエスト開始")
        Check("preview 差分と回数",
              preview.Items(1).BeforeText = "るなりあとほしくずクエスト" AndAlso
              preview.Items(1).AfterText = "ルナリアと星屑クエスト" AndAlso
              preview.Items(1).ReplacementCount = 2 AndAlso preview.TotalReplacements = 3)
        ' 2件目を除外して適用する
        preview.Items(1).Included = False
        Check("preview 除外後の予定数",
              preview.IncludedCues = 1 AndAlso preview.IncludedReplacements = 1)
        Dim report = DictionaryEngine.ApplyPreview(doc, preview)
        Check("preview 除外した行は変わらない",
              doc.Cues(0).Text = "星屑クエスト開始" AndAlso
              doc.Cues(1).Text = "るなりあとほしくずクエスト" AndAlso
              report.ChangedCues = 1 AndAlso report.TotalReplacements = 1)
        ' プレビュー後に手で直された行は上書きしない
        Dim doc2 = DocOf(Cue(0, 3000, "るなりあが来た"))
        Dim preview2 = DictionaryEngine.BuildPreview(doc2, entries)
        doc2.Cues(0).Text = "手で直した文"
        Dim report2 = DictionaryEngine.ApplyPreview(doc2, preview2)
        Check("preview 手修正済みは上書きしない",
              doc2.Cues(0).Text = "手で直した文" AndAlso report2.ChangedCues = 0)
        Check("preview 空辞書は0件",
              DictionaryEngine.BuildPreview(doc, New List(Of DictionaryEntry)).Items.Count = 0)
    End Sub

    ' ---------- 品質チェック(decision69) ----------

    Private Sub TestQualityCheck()
        ' 推奨12字/秒超・上限16字/秒以下は「読む余裕が少ない」だけ(上限超過と重複しない)
        Dim tight = DocOf(Cue(0, 1000, New String("あ"c, 14)))
        Dim tightKinds = Kinds(tight)
        Check("quality 読む余裕が少ない",
              tightKinds.Contains(CheckIssueKind.ReadingMarginLow) AndAlso
              Not tightKinds.Contains(CheckIssueKind.CharsPerSecond),
              $"({String.Join(",", tightKinds)})")
        Dim over = DocOf(Cue(0, 1000, New String("あ"c, 20)))
        Dim overKinds = Kinds(over)
        Check("quality 上限超過は従来指摘のみ",
              overKinds.Contains(CheckIssueKind.CharsPerSecond) AndAlso
              Not overKinds.Contains(CheckIssueKind.ReadingMarginLow))
        Check("quality 行の偏り",
              Kinds(DocOf(Cue(0, 5000, "短い" & vbLf & "とても長い二行目の文章ですよ"))).
                  Contains(CheckIssueKind.LineImbalance))
        Check("quality 間隔が短い",
              Kinds(DocOf(Cue(0, 3000, "前の文です"), Cue(3100, 6000, "次の文です"))).
                  Contains(CheckIssueKind.GapTooShort))
        Check("quality 間隔が十分なら出ない",
              Not Kinds(DocOf(Cue(0, 3000, "前の文です"), Cue(3400, 6400, "次の文です"))).
                  Contains(CheckIssueKind.GapTooShort))
        Check("quality 短い文の長い表示",
              Kinds(DocOf(Cue(0, 5000, "うん"))).Contains(CheckIssueKind.ShortTextLongDisplay))
        Check("quality 最長超過と重複しない",
              Not Kinds(DocOf(Cue(0, 9000, "うん"))).Contains(CheckIssueKind.ShortTextLongDisplay))
        Check("quality 同じ本文の連続",
              Kinds(DocOf(Cue(0, 3000, "同じ文です"), Cue(3500, 6500, "同じ文です"))).
                  Contains(CheckIssueKind.RepeatedText))

        Dim clean = DocOf(Cue(0, 3000, "こんばんは、星空ミントです"),
                          Cue(3500, 6500, "今日も星屑クエストを進めます"))
        Dim cleanQuality = SubtitleChecker.ComputeQuality(clean)
        Check("quality 正常は高スコア",
              cleanQuality.Score = 100 AndAlso cleanQuality.Grade = "A" AndAlso
              cleanQuality.TightReadingCues = 0,
              $"({cleanQuality.Summary()})")
        Dim bad = DocOf(Cue(0, 500, "、禁則で短い"), Cue(600, 1100, "、禁則で短い"))
        Dim badQuality = SubtitleChecker.ComputeQuality(bad)
        Check("quality 指摘が多いとスコアが下がる",
              badQuality.Score < cleanQuality.Score AndAlso badQuality.CuesWithIssues = 2 AndAlso
              badQuality.AverageDurationSec > 0,
              $"({badQuality.Summary()})")
        Check("quality 空文書でも落ちない",
              SubtitleChecker.ComputeQuality(New SubtitleDocument()).Score = 0)
        Check("quality レポートにスコアが入る",
              SubtitleChecker.ToReportText(clean, SubtitleChecker.Check(clean)).
                  Contains("品質スコア"))
    End Sub

    ' ---------- 版・設定 ----------

    Private Sub TestEditionGates()
        Check("edition 無料版", EditionGate.Current = Edition.Free AndAlso Not EditionGate.IsPro)
        Check("edition 無料機能ON", EditionGate.CanApplyDictionary AndAlso EditionGate.CanCheckSubtitles AndAlso
              EditionGate.CanExportSrt AndAlso EditionGate.CanExportAss)
        Check("edition 有料機能OFF", Not EditionGate.CanAutoLearnDictionary AndAlso
              Not EditionGate.CanUseChannelPacks AndAlso Not EditionGate.CanBatchProcess AndAlso
              Not EditionGate.CanExtractProperNouns AndAlso
              Not EditionGate.CanOneClickRegisterFromDiff AndAlso
              Not EditionGate.CanSegmentPlayback)
        Check("edition プレビューと品質チェックON",
              EditionGate.CanPreviewDictionaryApply AndAlso EditionGate.CanQualityCheck)
    End Sub

    Private Sub TestSettingsRoundTrip(outputDir As String)
        Dim settingsPath = Path.Combine(outputDir, "test-settings.json")
        Dim settings As New AppSettings With {.MaxCharsPerLine = 16, .AssFontSize = 60}
        SettingsStore.SaveSettings(settingsPath, settings)
        Dim loaded = SettingsStore.LoadSettings(settingsPath)
        Check("設定 往復", loaded.MaxCharsPerLine = 16 AndAlso loaded.AssFontSize = 60)

        Dim dictPath = Path.Combine(outputDir, "test-dictionary.json")
        SettingsStore.SaveDictionary(dictPath, SampleEntries())
        Dim dict = SettingsStore.LoadDictionary(dictPath)
        Check("辞書 往復", dict.Count = SampleEntries().Count AndAlso dict(0).Correct = "星空ミント")

        File.WriteAllText(Path.Combine(outputDir, "test-broken.json"), "{壊れたJSON", Encoding.UTF8)
        Check("設定 壊れていても既定に戻る",
              SettingsStore.LoadSettings(Path.Combine(outputDir, "test-broken.json")).MaxCharsPerLine = 20)
    End Sub

    ' ---------- サンプル生成(架空の内容) ----------

    Public Function SampleEntries() As List(Of DictionaryEntry)
        Return New List(Of DictionaryEntry) From {
            New DictionaryEntry With {.Wrong = "ほしぞらみんと", .Correct = "星空ミント", .Note = "配信者名(架空)"},
            New DictionaryEntry With {.Wrong = "ほしくずクエスト", .Correct = "星屑クエスト", .Note = "ゲーム名(架空)"},
            New DictionaryEntry With {.Wrong = "るなりあ", .Correct = "ルナリア", .Note = "登場人物(架空)"},
            New DictionaryEntry With {.Wrong = "みにまっぷ", .Correct = "ミニマップ"},
            New DictionaryEntry With {.Wrong = "ぼすせん", .Correct = "ボス戦"},
            New DictionaryEntry With {.Wrong = "かいふくやく", .Correct = "回復薬"}}
    End Function

    Public Function SampleDocument() As SubtitleDocument
        Dim doc = DocOf(
            Cue(1000, 4000, "こんばんは、ほしぞらみんとです"),
            Cue(4200, 7000, "今日はほしくずクエストの続きです"),
            Cue(7200, 10000, "るなりあが待ってるはず"),
            Cue(10200, 13000, "みにまっぷを見て進もう"),
            Cue(13200, 16500, "ぼすせんの前にかいふくやくを買う"),
            Cue(16700, 17200, "あ、敵だ！"),
            Cue(17500, 21000, "、これは行頭禁則の例です"),
            Cue(21200, 25000, "この行はとても長くて一行に収まらない字幕の例になっています"),
            Cue(25200, 29000, "ＬＶ１２まで上がったよ"),
            Cue(28500, 32000, "重なりの例です"))
        doc.Title = "サンプル字幕(架空の配信)"
        Return doc
    End Function

    Private Sub TestSamples(outputDir As String)
        Dim input = SampleDocument()
        SubtitleIO.SaveTextFile(Path.Combine(outputDir, "sample_input.srt"), SubtitleIO.ToSrt(input))

        Dim dictTsv As New StringBuilder()
        dictTsv.AppendLine("誤変換" & vbTab & "正表記" & vbTab & "メモ")
        For Each e In SampleEntries()
            dictTsv.AppendLine($"{e.Wrong}{vbTab}{e.Correct}{vbTab}{e.Note}")
        Next
        File.WriteAllText(Path.Combine(outputDir, "sample_dictionary.tsv"),
                          dictTsv.ToString(), New UTF8Encoding(True))

        Dim output = input.Clone()
        Dim report = DictionaryEngine.ApplyToDocument(output, SampleEntries())
        DictionaryEngine.ApplyNotationToDocument(output, New NotationRules())
        SubtitleIO.SaveTextFile(Path.Combine(outputDir, "sample_output.srt"), SubtitleIO.ToSrt(output))
        SubtitleIO.SaveTextFile(Path.Combine(outputDir, "sample_output.ass"),
                                SubtitleIO.ToAss(output, New AssStyleOptions()))

        Dim issues = SubtitleChecker.Check(output, New CheckOptions())
        File.WriteAllText(Path.Combine(outputDir, "sample_check_report.txt"),
                          SubtitleChecker.ToReportText(output, issues), New UTF8Encoding(False))

        Dim outText = String.Join(vbLf, output.Cues.Select(Function(c) c.Text))
        Check("sample 固有名詞が修正される",
              outText.Contains("星空ミント") AndAlso outText.Contains("星屑クエスト") AndAlso
              outText.Contains("ルナリア") AndAlso outText.Contains("ミニマップ") AndAlso
              outText.Contains("ボス戦") AndAlso outText.Contains("回復薬"))
        Check("sample 誤変換が残らない", Not outText.Contains("ほしぞらみんと") AndAlso
              Not outText.Contains("るなりあ"))
        Check("sample 表記統一(LV12)", outText.Contains("LV12"))
        Check("sample 置換6か所", report.TotalReplacements = 6, $"(total={report.TotalReplacements})")
        Check("sample チェックで禁則・行長・短時間・重なりを検出",
              issues.Any(Function(i) i.Kind = CheckIssueKind.KinsokuLineStart) AndAlso
              issues.Any(Function(i) i.Kind = CheckIssueKind.LineTooLong) AndAlso
              issues.Any(Function(i) i.Kind = CheckIssueKind.DurationTooShort) AndAlso
              issues.Any(Function(i) i.Kind = CheckIssueKind.Overlap),
              $"({String.Join(" / ", issues)})")

        ' ファイル経由の往復と壊れたファイル
        Dim loaded = SubtitleIO.LoadFile(Path.Combine(outputDir, "sample_output.srt"))
        Check("sample ファイル往復", loaded.Document.Cues.Count = 10 AndAlso Not loaded.HasWarnings)
        Dim brokenPath = Path.Combine(outputDir, "sample_broken.srt")
        File.WriteAllText(brokenPath, "字幕ではない文章" & vbLf & vbLf &
                          "1" & vbLf & "00:00:05,000 --> 00:00:02,000" & vbLf & "時刻逆転の例",
                          New UTF8Encoding(False))
        Dim brokenLoaded = SubtitleIO.LoadFile(brokenPath)
        Check("sample 壊れたファイルでも落ちない",
              brokenLoaded.Document.Cues.Count = 1 AndAlso brokenLoaded.Warnings.Count >= 2)
        Dim emptyPath = Path.Combine(outputDir, "sample_empty.srt")
        File.WriteAllText(emptyPath, "", New UTF8Encoding(False))
        Check("sample 空ファイルでも落ちない",
              SubtitleIO.LoadFile(emptyPath).Document.Cues.Count = 0)
    End Sub

End Module
