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
                If options.MaxCharsPerSecond > 0 AndAlso cue.DurationMs > 0 Then
                    Dim cps = cue.CharCount() / (cue.DurationMs / 1000.0)
                    If cps > options.MaxCharsPerSecond Then
                        issues.Add(Make(idx, CheckIssueKind.CharsPerSecond,
                            $"文字数が多すぎます({cps:0.0}字/秒 > {options.MaxCharsPerSecond:0}字/秒)。表示時間を延ばすか文を分けてください。"))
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
                End If
            End If
            Dim lines = cue.Lines()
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

    Private Function Make(cueIndex As Integer, kind As CheckIssueKind, message As String) As CheckIssue
        Return New CheckIssue With {.CueIndex = cueIndex, .Kind = kind, .Message = message}
    End Function

    ''' <summary>チェック結果をテキストレポートにする。</summary>
    Public Function ToReportText(doc As SubtitleDocument, issues As List(Of CheckIssue)) As String
        Dim sb As New Text.StringBuilder()
        sb.AppendLine($"字幕{doc.Cues.Count}件 / 指摘{issues.Count}件")
        For Each issue In issues
            sb.AppendLine(issue.ToString())
        Next
        If issues.Count = 0 Then sb.AppendLine("指摘はありません。")
        Return sb.ToString()
    End Function

End Module
