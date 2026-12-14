Imports System.Text

''' <summary>固有名詞辞書の1件(誤変換→正表記)。</summary>
Public Class DictionaryEntry
    Public Property Wrong As String = ""
    Public Property Correct As String = ""
    Public Property Note As String = ""

    Public Function Clone() As DictionaryEntry
        Return New DictionaryEntry With {.Wrong = Wrong, .Correct = Correct, .Note = Note}
    End Function
End Class

''' <summary>辞書適用の結果。</summary>
Public Class ApplyReport
    Public Property TotalReplacements As Integer
    Public Property ChangedCues As Integer
    ''' <summary>誤変換表記→置換回数。</summary>
    Public Property CountsByWrong As New Dictionary(Of String, Integer)

    Public Function Summary() As String
        Return $"{ChangedCues}件の字幕で、合計{TotalReplacements}か所を修正しました。"
    End Function
End Class

''' <summary>表記統一ルールのON/OFF。</summary>
Public Class NotationRules
    ''' <summary>全角英数字を半角にする(例: ＡＢＣ１２３→ABC123)。</summary>
    Public Property FullwidthAlnumToHalf As Boolean = True
    ''' <summary>行頭・行末の空白を取り除く。</summary>
    Public Property TrimLineSpaces As Boolean = True
    ''' <summary>連続する空白を1つにまとめる。</summary>
    Public Property CollapseSpaces As Boolean = True
    ''' <summary>全角の!と?を半角にする(既定OFF。日本語字幕では全角が自然なため)。</summary>
    Public Property FullwidthExclamationToHalf As Boolean = False
End Class

''' <summary>
''' 固有名詞辞書の適用と表記統一。
''' 置換は左から1回だけ走査し、長い誤変換を優先する
''' (置換後の文字列を再び置換対象にしないので、連鎖置換で壊れない)。
''' </summary>
Public Module DictionaryEngine

    ''' <summary>使える辞書だけに絞る(空・同一・重複を除く)。</summary>
    Public Function NormalizeEntries(entries As IEnumerable(Of DictionaryEntry)) As List(Of DictionaryEntry)
        Dim result As New List(Of DictionaryEntry)
        Dim seen As New HashSet(Of String)(StringComparer.Ordinal)
        If entries Is Nothing Then Return result
        For Each e In entries
            If e Is Nothing Then Continue For
            Dim wrong = If(e.Wrong, "").Trim()
            Dim correct = If(e.Correct, "").Trim()
            If wrong = "" OrElse correct = "" OrElse wrong = correct Then Continue For
            If Not seen.Add(wrong) Then Continue For
            result.Add(New DictionaryEntry With {.Wrong = wrong, .Correct = correct, .Note = If(e.Note, "")})
        Next
        Return result
    End Function

    ''' <summary>文書全体に辞書を適用する(文書を直接書き換える)。</summary>
    Public Function ApplyToDocument(doc As SubtitleDocument,
                                    entries As IEnumerable(Of DictionaryEntry)) As ApplyReport
        Dim report As New ApplyReport()
        Dim usable = NormalizeEntries(entries)
        usable.Sort(Function(a, b) b.Wrong.Length.CompareTo(a.Wrong.Length))
        If usable.Count = 0 Then Return report
        For Each cue In doc.Cues
            Dim before = If(cue.Text, "")
            Dim after = ApplyToText(before, usable, report)
            If after <> before Then
                cue.Text = after
                report.ChangedCues += 1
            End If
        Next
        Return report
    End Function

    ''' <summary>1つの文字列に辞書を適用する。</summary>
    Public Function ApplyToText(text As String,
                                entries As IEnumerable(Of DictionaryEntry),
                                Optional report As ApplyReport = Nothing) As String
        If String.IsNullOrEmpty(text) Then Return If(text, "")
        Dim usable = NormalizeEntries(entries)
        usable.Sort(Function(a, b) b.Wrong.Length.CompareTo(a.Wrong.Length))
        If usable.Count = 0 Then Return text
        Dim sb As New StringBuilder(text.Length)
        Dim i As Integer = 0
        While i < text.Length
            Dim matched As DictionaryEntry = Nothing
            For Each e In usable
                If i + e.Wrong.Length > text.Length Then Continue For
                If String.Compare(text, i, e.Wrong, 0, e.Wrong.Length, StringComparison.Ordinal) <> 0 Then Continue For
                If IsAsciiWord(e.Wrong) AndAlso Not HasWordBoundary(text, i, e.Wrong.Length) Then Continue For
                matched = e
                Exit For
            Next
            If matched IsNot Nothing Then
                sb.Append(matched.Correct)
                i += matched.Wrong.Length
                If report IsNot Nothing Then
                    report.TotalReplacements += 1
                    Dim c As Integer = 0
                    report.CountsByWrong.TryGetValue(matched.Wrong, c)
                    report.CountsByWrong(matched.Wrong) = c + 1
                End If
            Else
                sb.Append(text(i))
                i += 1
            End If
        End While
        Return sb.ToString()
    End Function

    ''' <summary>英数字だけの誤変換か(単語境界チェックの対象)。</summary>
    Private Function IsAsciiWord(s As String) As Boolean
        For Each ch In s
            If Not ((ch >= "A"c AndAlso ch <= "Z"c) OrElse
                    (ch >= "a"c AndAlso ch <= "z"c) OrElse
                    (ch >= "0"c AndAlso ch <= "9"c)) Then Return False
        Next
        Return s.Length > 0
    End Function

    Private Function HasWordBoundary(text As String, start As Integer, length As Integer) As Boolean
        If start > 0 AndAlso IsAsciiAlnum(text(start - 1)) Then Return False
        Dim after = start + length
        If after < text.Length AndAlso IsAsciiAlnum(text(after)) Then Return False
        Return True
    End Function

    Private Function IsAsciiAlnum(ch As Char) As Boolean
        Return (ch >= "A"c AndAlso ch <= "Z"c) OrElse
               (ch >= "a"c AndAlso ch <= "z"c) OrElse
               (ch >= "0"c AndAlso ch <= "9"c)
    End Function

    ' ---------- 表記統一 ----------

    ''' <summary>文書全体に表記統一ルールを適用し、変わった字幕数を返す。</summary>
    Public Function ApplyNotationToDocument(doc As SubtitleDocument, rules As NotationRules) As Integer
        If rules Is Nothing Then Return 0
        Dim changed As Integer = 0
        For Each cue In doc.Cues
            Dim before = If(cue.Text, "")
            Dim after = ApplyNotationToText(before, rules)
            If after <> before Then
                cue.Text = after
                changed += 1
            End If
        Next
        Return changed
    End Function

    Public Function ApplyNotationToText(text As String, rules As NotationRules) As String
        If String.IsNullOrEmpty(text) OrElse rules Is Nothing Then Return If(text, "")
        Dim lines = text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(vbLf)
        For li As Integer = 0 To lines.Length - 1
            Dim line = lines(li)
            If rules.FullwidthAlnumToHalf OrElse rules.FullwidthExclamationToHalf Then
                Dim sb As New StringBuilder(line.Length)
                For Each ch In line
                    Dim code = AscW(ch)
                    If rules.FullwidthAlnumToHalf AndAlso
                       ((code >= &HFF21 AndAlso code <= &HFF3A) OrElse
                        (code >= &HFF41 AndAlso code <= &HFF5A) OrElse
                        (code >= &HFF10 AndAlso code <= &HFF19)) Then
                        sb.Append(ChrW(code - &HFEE0))
                    ElseIf rules.FullwidthExclamationToHalf AndAlso (ch = "！"c OrElse ch = "？"c) Then
                        sb.Append(If(ch = "！"c, "!"c, "?"c))
                    Else
                        sb.Append(ch)
                    End If
                Next
                line = sb.ToString()
            End If
            If rules.CollapseSpaces Then
                line = System.Text.RegularExpressions.Regex.Replace(line, "[ 　]{2,}", " ")
            End If
            If rules.TrimLineSpaces Then
                line = line.Trim(" "c, "　"c, ChrW(9))
            End If
            lines(li) = line
        Next
        Return String.Join(vbLf, lines)
    End Function

End Module
