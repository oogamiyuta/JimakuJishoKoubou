Imports System.Globalization

''' <summary>チェックの種類。</summary>
Public Enum CheckIssueKind
    KinsokuLineStart = 0   ' 行頭禁則
    KinsokuLineEnd = 1     ' 行末禁則
    LineTooLong = 2        ' 1行の文字数超過
    TooManyLines = 3       ' 行数超過
    DurationTooShort = 4   ' 表示時間が短い
    DurationTooLong = 5    ' 表示時間が長い
    CharsPerSecond = 6     ' 文字数に対して表示時間が短い
    ReversedTime = 7       ' 時刻逆転
    Overlap = 8            ' 前の字幕と重なっている
    OutOfOrder = 9         ' 開始時刻の順序が前後している
    EmptyText = 10         ' 本文が空
    ReadingMarginLow = 11  ' 読了に必要な時間に対して表示の余裕が少ない
    LineImbalance = 12     ' 複数行の文字数の偏りが大きい
    GapTooShort = 13       ' 前の字幕との間隔が短くちらつく
    ShortTextLongDisplay = 14 ' 短い文が長く表示され続けている
    RepeatedText = 15      ' 前の字幕と本文が同じ
End Enum

''' <summary>チェック結果1件。</summary>
Public Class CheckIssue
    Public Property CueIndex As Integer
    Public Property Kind As CheckIssueKind
    Public Property Message As String = ""

    Public Overrides Function ToString() As String
        Return $"#{CueIndex} {Message}"
    End Function
End Class

''' <summary>チェック条件。</summary>
Public Class CheckOptions
    ''' <summary>1行の最大文字数(既定20字)。</summary>
    Public Property MaxCharsPerLine As Integer = 20
    ''' <summary>最大行数(既定2行)。</summary>
    Public Property MaxLines As Integer = 2
    ''' <summary>最短表示時間(ミリ秒、既定800)。</summary>
    Public Property MinDurationMs As Long = 800
    ''' <summary>最長表示時間(ミリ秒、既定7000。0で無効)。</summary>
    Public Property MaxDurationMs As Long = 7000
    ''' <summary>1秒あたりの最大文字数(既定16字/秒。0で無効)。</summary>
    Public Property MaxCharsPerSecond As Double = 16.0
    ''' <summary>
    ''' 読了余裕の目安となる推奨文字数/秒(既定12字/秒。0で無効)。
    ''' 上限(MaxCharsPerSecond)は超えていないが推奨を超える字幕を
    ''' 「読む余裕が少ない」として別に知らせる(上限超過とは重複させない)。
    ''' </summary>
    Public Property RecommendedCharsPerSecond As Double = 12.0
    ''' <summary>字幕同士の最小間隔(ミリ秒、既定200。0で無効)。</summary>
    Public Property MinGapMs As Long = 200
    ''' <summary>短い文とみなす文字数(既定4字以下)。</summary>
    Public Property ShortTextMaxChars As Integer = 4
    ''' <summary>短い文の表示が長いとみなす時間(ミリ秒、既定4000。0で無効)。</summary>
    Public Property ShortTextLongDisplayMs As Long = 4000
End Class

''' <summary>表示時間と文字数から見た字幕全体の品質サマリー。</summary>
Public Class QualitySummary
    Public Property CueCount As Integer
    Public Property IssueCount As Integer
    ''' <summary>指摘のある字幕数。</summary>
    Public Property CuesWithIssues As Integer
    ''' <summary>平均表示時間(秒)。</summary>
    Public Property AverageDurationSec As Double
    ''' <summary>平均文字数/秒(時刻が正常な字幕のみ)。</summary>
    Public Property AverageCharsPerSecond As Double
    ''' <summary>推奨文字数/秒を超えた字幕数(上限超過を含む)。</summary>
    Public Property TightReadingCues As Integer
    ''' <summary>0-100の目安スコア(指摘の密度から算出)。</summary>
    Public Property Score As Integer

    Public ReadOnly Property Grade As String
        Get
            If CueCount = 0 Then Return "-"
            If Score >= 95 Then Return "A"
            If Score >= 85 Then Return "B"
            If Score >= 70 Then Return "C"
            Return "D"
        End Get
    End Property

    Public Function Summary() As String
        If CueCount = 0 Then Return "品質: 字幕がありません。"
        Return $"品質スコア {Score}点({Grade}) / 指摘{IssueCount}件" &
               $"(指摘のある字幕{CuesWithIssues}/{CueCount}件) / " &
               $"平均表示{AverageDurationSec:0.0}秒 / 平均{AverageCharsPerSecond:0.0}字/秒 / " &
               $"読む余裕の少ない字幕{TightReadingCues}件"
    End Function
End Class

''' <summary>
''' 日本語字幕の基本チェック。
''' 禁則(行頭・行末)、1行文字数、行数、表示時間、重なり、時刻逆転を見る。
''' </summary>
Public Module SubtitleChecker

    ' 行頭に置けない文字(句読点・閉じ括弧・小書き仮名・長音など)
    Private Const KinsokuStartChars As String =
        "、。,.!?！？:;：；・…‥ー～〜" &
        ")）]］}｝」』】〉》〕" &
        "ぁぃぅぇぉっゃゅょゎァィゥェォッャュョヮヵヶ"
    ' 行末に置けない文字(開き括弧)
    Private Const KinsokuEndChars As String = "([｛{「『【〈《〔"

    Public Function Check(doc As SubtitleDocument, Optional options As CheckOptions = Nothing) As List(Of CheckIssue)
        If options Is Nothing Then options = New CheckOptions()
        Dim issues As New List(Of CheckIssue)
        Dim prev As SubtitleCue = Nothing
        For Each cue In doc.Cues
            Dim idx = cue.Index
            If String.IsNullOrWhiteSpace(cue.Text) Then
                issues.Add(Make(idx, CheckIssueKind.EmptyText, "本文が空です。"))
            End If
            If cue.EndMs <= cue.StartMs Then
                issues.Add(Make(idx, CheckIssueKind.ReversedTime,
                    $"時刻逆転です(開始 {SubtitleIO.FormatSrtTime(cue.StartMs)} / 終了 {SubtitleIO.FormatSrtTime(cue.EndMs)})。"))
            Else
                If cue.DurationMs < options.MinDurationMs Then
                    issues.Add(Make(idx, CheckIssueKind.DurationTooShort,
                        $"表示時間が短すぎます({cue.DurationMs / 1000.0:0.00}秒 < {options.MinDurationMs / 1000.0:0.00}秒)。"))
                End If
                If options.MaxDurationMs > 0 AndAlso cue.DurationMs > options.MaxDurationMs Then
                    issues.Add(Make(idx, CheckIssueKind.DurationTooLong,
                        $"表示時間が長すぎます({cue.DurationMs / 1000.0:0.0}秒 > {options.MaxDurationMs / 1000.0:0.0}秒)。"))
                End If
                If cue.DurationMs > 0 Then
                    Dim chars = cue.CharCount()
                    Dim cps = chars / (cue.DurationMs / 1000.0)
                    If options.MaxCharsPerSecond > 0 AndAlso cps > options.MaxCharsPerSecond Then
                        issues.Add(Make(idx, CheckIssueKind.CharsPerSecond,
                            $"文字数が多すぎます({cps:0.0}字/秒 > {options.MaxCharsPerSecond:0}字/秒)。表示時間を延ばすか文を分けてください。"))
                    ElseIf options.RecommendedCharsPerSecond > 0 AndAlso
                           cps > options.RecommendedCharsPerSecond Then
                        ' 上限超過とは重ねず、読了余裕が少ない段階だけを知らせる
                        Dim neededSec = chars / options.RecommendedCharsPerSecond
                        issues.Add(Make(idx, CheckIssueKind.ReadingMarginLow,
                            $"読む余裕が少ないです({chars}字に{cue.DurationMs / 1000.0:0.0}秒、" &
                            $"推奨{options.RecommendedCharsPerSecond:0}字/秒では約{neededSec:0.0}秒必要)。"))
                    End If
                    If options.ShortTextLongDisplayMs > 0 AndAlso
                       chars > 0 AndAlso chars <= options.ShortTextMaxChars AndAlso
                       cue.DurationMs >= options.ShortTextLongDisplayMs AndAlso
                       Not (options.MaxDurationMs > 0 AndAlso cue.DurationMs > options.MaxDurationMs) Then
                        issues.Add(Make(idx, CheckIssueKind.ShortTextLongDisplay,
                            $"短い文({chars}字)が{cue.DurationMs / 1000.0:0.0}秒表示され続けています。" &
                            "次の字幕とつなぐか終了を早めると読みやすくなります。"))
                    End If
                End If
            End If
            If prev IsNot Nothing Then
                If cue.StartMs < prev.StartMs Then
                    issues.Add(Make(idx, CheckIssueKind.OutOfOrder,
                        "開始時刻が前の字幕より前になっています。"))
                ElseIf cue.StartMs < prev.EndMs Then
                    issues.Add(Make(idx, CheckIssueKind.Overlap,
                        $"前の字幕と表示が重なっています({(prev.EndMs - cue.StartMs) / 1000.0:0.00}秒)。"))
                ElseIf options.MinGapMs > 0 AndAlso cue.StartMs - prev.EndMs < options.MinGapMs Then
                    issues.Add(Make(idx, CheckIssueKind.GapTooShort,
                        $"前の字幕との間隔が短いです({cue.StartMs - prev.EndMs}ms < {options.MinGapMs}ms)。ちらついて見えることがあります。"))
                End If
                If Not String.IsNullOrWhiteSpace(cue.Text) AndAlso
                   String.Equals(NormalizeForCompare(cue.Text), NormalizeForCompare(prev.Text),
                                 StringComparison.Ordinal) Then
                    issues.Add(Make(idx, CheckIssueKind.RepeatedText,
                        "前の字幕と同じ本文が続いています。つなげて表示時間を延ばすか確認してください。"))
                End If
            End If
            Dim lines = cue.Lines()
            If lines.Length >= 2 Then
                Dim counts = lines.Where(Function(l) l <> "").
                    Select(Function(l) New StringInfo(l).LengthInTextElements).ToList()
                If counts.Count >= 2 Then
                    Dim longest = counts.Max()
                    Dim shortest = counts.Min()
                    If shortest > 0 AndAlso longest - shortest >= 8 AndAlso
                       longest >= shortest * 2.5 Then
                        issues.Add(Make(idx, CheckIssueKind.LineImbalance,
                            $"行の文字数が偏っています({String.Join("/", counts)}字)。改行位置をそろえると読みやすくなります。"))
                    End If
                End If
            End If
            If lines.Length > options.MaxLines Then
                issues.Add(Make(idx, CheckIssueKind.TooManyLines,
                    $"{lines.Length}行あります(上限{options.MaxLines}行)。"))
            End If
            For li As Integer = 0 To lines.Length - 1
                Dim line = lines(li)
                If line = "" Then Continue For
                Dim count = New StringInfo(line).LengthInTextElements
                If count > options.MaxCharsPerLine Then
                    issues.Add(Make(idx, CheckIssueKind.LineTooLong,
                        $"{li + 1}行目が{count}字あります(上限{options.MaxCharsPerLine}字)。"))
                End If
                Dim first = line(0)
                If KinsokuStartChars.Contains(first) Then
                    issues.Add(Make(idx, CheckIssueKind.KinsokuLineStart,
                        $"{li + 1}行目の行頭が禁則文字「{first}」です。"))
                End If
                Dim last = line(line.Length - 1)
                If KinsokuEndChars.Contains(last) Then
                    issues.Add(Make(idx, CheckIssueKind.KinsokuLineEnd,
                        $"{li + 1}行目の行末が禁則文字「{last}」です。"))
                End If
            Next
            prev = cue
        Next
        Return issues
    End Function

    Private Function NormalizeForCompare(text As String) As String
        If String.IsNullOrWhiteSpace(text) Then Return ""
        Return String.Join("", text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).
                           Split(vbLf).Select(Function(l) l.Trim()))
    End Function

    ''' <summary>
    ''' 表示時間と文字数を中心に、字幕全体の品質サマリーを出す。
    ''' issuesを渡さない場合は内部でチェックを実行する。
    ''' </summary>
    Public Function ComputeQuality(doc As SubtitleDocument,
                                   Optional options As CheckOptions = Nothing,
                                   Optional issues As List(Of CheckIssue) = Nothing) As QualitySummary
        If options Is Nothing Then options = New CheckOptions()
        If issues Is Nothing Then issues = Check(doc, options)
        Dim summary As New QualitySummary With {
            .CueCount = doc.Cues.Count, .IssueCount = issues.Count,
            .CuesWithIssues = issues.Select(Function(i) i.CueIndex).Distinct().Count()}
        Dim valid = doc.Cues.Where(Function(c) c.DurationMs > 0).ToList()
        If valid.Count > 0 Then
            summary.AverageDurationSec = valid.Average(Function(c) c.DurationMs / 1000.0)
            summary.AverageCharsPerSecond =
                valid.Average(Function(c) c.CharCount() / (c.DurationMs / 1000.0))
            Dim threshold = If(options.RecommendedCharsPerSecond > 0,
                               options.RecommendedCharsPerSecond, options.MaxCharsPerSecond)
            If threshold > 0 Then
                summary.TightReadingCues = valid.Where(
                    Function(c) c.CharCount() / (c.DurationMs / 1000.0) > threshold).Count()
            End If
        End If
        If summary.CueCount = 0 Then
            summary.Score = 0
        Else
            ' 指摘1件あたりの密度で減点する(同じ字幕への重い指摘も拾う)
            Dim penalty = issues.Count * 100.0 / summary.CueCount
            summary.Score = Math.Max(0, Math.Min(100, CInt(Math.Round(100.0 - penalty))))
        End If
        Return summary
    End Function

    Private Function Make(cueIndex As Integer, kind As CheckIssueKind, message As String) As CheckIssue
        Return New CheckIssue With {.CueIndex = cueIndex, .Kind = kind, .Message = message}
    End Function

    ''' <summary>チェック結果をテキストレポートにする。</summary>
    Public Function ToReportText(doc As SubtitleDocument, issues As List(Of CheckIssue)) As String
        Dim sb As New Text.StringBuilder()
        sb.AppendLine($"字幕{doc.Cues.Count}件 / 指摘{issues.Count}件")
        sb.AppendLine(ComputeQuality(doc, Nothing, issues).Summary())
        For Each issue In issues
            sb.AppendLine(issue.ToString())
        Next
        If issues.Count = 0 Then sb.AppendLine("指摘はありません。")
        Return sb.ToString()
    End Function

End Module
