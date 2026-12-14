Imports System.Globalization
Imports System.Text
Imports System.Text.RegularExpressions

''' <summary>ASS書き出しの見た目設定(焼き込み用)。</summary>
Public Class AssStyleOptions
    Public Property FontName As String = "Yu Gothic UI"
    Public Property FontSize As Integer = 54
    ''' <summary>画面下からの余白(px、1920x1080基準)。</summary>
    Public Property MarginV As Integer = 40
    Public Property OutlineWidth As Integer = 3
End Class

''' <summary>
''' SRT / ASS の読み書き。
''' SRT: YouTube字幕用。ASS: 動画への焼き込み用。
''' 壊れた入力でも例外で落とさず、警告を残して読める分だけ読む。
''' </summary>
Public Module SubtitleIO

    Private ReadOnly SrtTimeLine As New Regex(
        "^\s*(?<s>\d{1,2}:\d{2}:\d{2}[,.]\d{1,3}|\d{1,2}:\d{2}[,.]\d{1,3})\s*-->\s*(?<e>\d{1,2}:\d{2}:\d{2}[,.]\d{1,3}|\d{1,2}:\d{2}[,.]\d{1,3})",
        RegexOptions.Compiled)
    Private ReadOnly HtmlTag As New Regex("<[^>]+>", RegexOptions.Compiled)
    Private ReadOnly AssOverrideTag As New Regex("\{[^}]*\}", RegexOptions.Compiled)

    ' ---------- 時刻 ----------

    ''' <summary>"01:02:03,456" / "1:02:03.45" / "02:03,456" をミリ秒へ。不正なら Nothing。</summary>
    Public Function ParseTimestamp(text As String) As Long?
        If String.IsNullOrWhiteSpace(text) Then Return Nothing
        Dim t = text.Trim().Replace(","c, "."c)
        Dim parts = t.Split(":"c)
        Try
            Dim hours As Long = 0
            Dim minutes As Long
            Dim secPart As String
            If parts.Length = 3 Then
                hours = Long.Parse(parts(0), CultureInfo.InvariantCulture)
                minutes = Long.Parse(parts(1), CultureInfo.InvariantCulture)
                secPart = parts(2)
            ElseIf parts.Length = 2 Then
                minutes = Long.Parse(parts(0), CultureInfo.InvariantCulture)
                secPart = parts(1)
            Else
                Return Nothing
            End If
            Dim secSplit = secPart.Split("."c)
            If secSplit.Length > 2 Then Return Nothing
            Dim seconds = Long.Parse(secSplit(0), CultureInfo.InvariantCulture)
            Dim ms As Long = 0
            If secSplit.Length = 2 Then
                Dim frac = (secSplit(1) & "000").Substring(0, 3)
                ms = Long.Parse(frac, CultureInfo.InvariantCulture)
            End If
            If minutes < 0 OrElse minutes > 59 OrElse seconds < 0 OrElse seconds > 59 OrElse hours < 0 Then
                Return Nothing
            End If
            Return ((hours * 60 + minutes) * 60 + seconds) * 1000 + ms
        Catch
            Return Nothing
        End Try
    End Function

    ''' <summary>SRT形式 "01:02:03,456"。負数は0扱い。</summary>
    Public Function FormatSrtTime(ms As Long) As String
        If ms < 0 Then ms = 0
        Dim ts = TimeSpan.FromMilliseconds(ms)
        Return String.Format(CultureInfo.InvariantCulture,
            "{0:00}:{1:00}:{2:00},{3:000}",
            CInt(Math.Floor(ts.TotalHours)), ts.Minutes, ts.Seconds, ts.Milliseconds)
    End Function

    ''' <summary>ASS形式 "1:02:03.45"(センチ秒)。負数は0扱い。</summary>
    Public Function FormatAssTime(ms As Long) As String
        If ms < 0 Then ms = 0
        Dim ts = TimeSpan.FromMilliseconds(ms)
        Dim centi = ts.Milliseconds \ 10
        Return String.Format(CultureInfo.InvariantCulture,
            "{0}:{1:00}:{2:00}.{3:00}",
            CInt(Math.Floor(ts.TotalHours)), ts.Minutes, ts.Seconds, centi)
    End Function

    ' ---------- SRT ----------

    Public Function ParseSrt(text As String) As ParseResult
        Dim result As New ParseResult()
        If String.IsNullOrWhiteSpace(text) Then
            result.Warnings.Add("ファイルが空か、字幕が含まれていません。")
            Return result
        End If
        Dim normalized = text.TrimStart(ChrW(&HFEFF)).Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
        Dim blocks = Regex.Split(normalized, "\n\s*\n")
        Dim blockNo As Integer = 0
        For Each block In blocks
            If String.IsNullOrWhiteSpace(block) Then Continue For
            blockNo += 1
            Dim lines = block.Split(vbLf)
            Dim timeLineIndex As Integer = -1
            Dim startMs As Long = 0
            Dim endMs As Long = 0
            For i As Integer = 0 To Math.Min(lines.Length - 1, 1)
                Dim m = SrtTimeLine.Match(lines(i))
                If m.Success Then
                    Dim s = ParseTimestamp(m.Groups("s").Value)
                    Dim e = ParseTimestamp(m.Groups("e").Value)
                    If s.HasValue AndAlso e.HasValue Then
                        timeLineIndex = i
                        startMs = s.Value
                        endMs = e.Value
                    End If
                    Exit For
                End If
            Next
            If timeLineIndex < 0 Then
                result.Warnings.Add($"{blockNo}番目のブロックに時刻行が無いため読み飛ばしました。")
                Continue For
            End If
            Dim bodyLines As New List(Of String)
            For i As Integer = timeLineIndex + 1 To lines.Length - 1
                bodyLines.Add(HtmlTag.Replace(lines(i), "").TrimEnd())
            Next
            While bodyLines.Count > 0 AndAlso bodyLines(bodyLines.Count - 1) = ""
                bodyLines.RemoveAt(bodyLines.Count - 1)
            End While
            Dim cue As New SubtitleCue With {
                .StartMs = startMs, .EndMs = endMs,
                .Text = String.Join(vbLf, bodyLines)}
            If endMs <= startMs Then
                result.Warnings.Add($"{blockNo}番目の字幕は終了時刻が開始時刻以下です(時刻逆転)。")
            End If
            result.Document.Cues.Add(cue)
        Next
        result.Document.Renumber()
        If result.Document.Cues.Count = 0 AndAlso result.Warnings.Count = 0 Then
            result.Warnings.Add("字幕が1件も読み取れませんでした。")
        End If
        Return result
    End Function

    Public Function ToSrt(doc As SubtitleDocument) As String
        Dim sb As New StringBuilder()
        Dim n As Integer = 0
        For Each cue In doc.Cues
            n += 1
            sb.AppendLine(n.ToString(CultureInfo.InvariantCulture))
            sb.AppendLine($"{FormatSrtTime(cue.StartMs)} --> {FormatSrtTime(cue.EndMs)}")
            sb.AppendLine(If(cue.Text, "").Replace(vbCrLf, vbLf).Replace(vbLf, vbCrLf))
            sb.AppendLine()
        Next
        Return sb.ToString()
    End Function

    ' ---------- ASS ----------

    Public Function ParseAss(text As String) As ParseResult
        Dim result As New ParseResult()
        If String.IsNullOrWhiteSpace(text) Then
            result.Warnings.Add("ファイルが空か、字幕が含まれていません。")
            Return result
        End If
        Dim normalized = text.TrimStart(ChrW(&HFEFF)).Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
        Dim section As String = ""
        Dim formatFields As String() = Nothing
        Dim lineNo As Integer = 0
        For Each rawLine In normalized.Split(vbLf)
            lineNo += 1
            Dim line = rawLine.Trim()
            If line = "" Then Continue For
            If line.StartsWith("[") AndAlso line.EndsWith("]") Then
                section = line.ToLowerInvariant()
                Continue For
            End If
            If section = "[script info]" Then
                If line.StartsWith("Title:", StringComparison.OrdinalIgnoreCase) Then
                    result.Document.Title = line.Substring(6).Trim()
                End If
                Continue For
            End If
            If section <> "[events]" Then Continue For
            If line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase) Then
                formatFields = line.Substring(7).Split(","c).
                    Select(Function(f) f.Trim().ToLowerInvariant()).ToArray()
                Continue For
            End If
            If line.StartsWith("Comment:", StringComparison.OrdinalIgnoreCase) Then Continue For
            If Not line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase) Then Continue For
            If formatFields Is Nothing Then
                formatFields = New String() {"layer", "start", "end", "style", "name",
                    "marginl", "marginr", "marginv", "effect", "text"}
            End If
            Dim payload = line.Substring(9)
            Dim fields = payload.Split(New Char() {","c}, formatFields.Length)
            If fields.Length < formatFields.Length Then
                result.Warnings.Add($"{lineNo}行目のDialogueは項目が足りないため読み飛ばしました。")
                Continue For
            End If
            Dim startMs As Long? = Nothing
            Dim endMs As Long? = Nothing
            Dim styleName As String = ""
            Dim body As String = ""
            For i As Integer = 0 To formatFields.Length - 1
                Select Case formatFields(i)
                    Case "start" : startMs = ParseTimestamp(fields(i))
                    Case "end" : endMs = ParseTimestamp(fields(i))
                    Case "style" : styleName = fields(i).Trim()
                    Case "text" : body = fields(i)
                End Select
            Next
            If Not startMs.HasValue OrElse Not endMs.HasValue Then
                result.Warnings.Add($"{lineNo}行目のDialogueは時刻が読めないため読み飛ばしました。")
                Continue For
            End If
            body = AssOverrideTag.Replace(body, "")
            body = body.Replace("\N", vbLf).Replace("\n", vbLf).Replace("\h", " ")
            Dim cue As New SubtitleCue With {
                .StartMs = startMs.Value, .EndMs = endMs.Value,
                .Text = body.Trim(), .StyleName = styleName}
            If endMs.Value <= startMs.Value Then
                result.Warnings.Add($"{lineNo}行目の字幕は終了時刻が開始時刻以下です(時刻逆転)。")
            End If
            result.Document.Cues.Add(cue)
        Next
        result.Document.Renumber()
        If result.Document.Cues.Count = 0 Then
            result.Warnings.Add("ASSの[Events]から字幕が1件も読み取れませんでした。")
        End If
        Return result
    End Function

    Public Function ToAss(doc As SubtitleDocument, Optional style As AssStyleOptions = Nothing) As String
        If style Is Nothing Then style = New AssStyleOptions()
        Dim sb As New StringBuilder()
        sb.AppendLine("[Script Info]")
        sb.AppendLine($"Title: {If(String.IsNullOrWhiteSpace(doc.Title), "字幕辞書工房", doc.Title)}")
        sb.AppendLine("ScriptType: v4.00+")
        sb.AppendLine("PlayResX: 1920")
        sb.AppendLine("PlayResY: 1080")
        sb.AppendLine("WrapStyle: 2")
        sb.AppendLine("ScaledBorderAndShadow: yes")
        sb.AppendLine()
        sb.AppendLine("[V4+ Styles]")
        sb.AppendLine("Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding")
        sb.AppendLine($"Style: Default,{style.FontName},{style.FontSize},&H00FFFFFF,&H000000FF,&H00000000,&H64000000,-1,0,0,0,100,100,0,0,1,{style.OutlineWidth},1,2,60,60,{style.MarginV},1")
        sb.AppendLine()
        sb.AppendLine("[Events]")
        sb.AppendLine("Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text")
        For Each cue In doc.Cues
            Dim body = If(cue.Text, "").Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
            body = body.Replace("{", "｛").Replace("}", "｝").Replace(vbLf, "\N")
            Dim styleName = If(String.IsNullOrWhiteSpace(cue.StyleName), "Default", cue.StyleName)
            sb.AppendLine($"Dialogue: 0,{FormatAssTime(cue.StartMs)},{FormatAssTime(cue.EndMs)},{styleName},,0,0,0,,{body}")
        Next
        Return sb.ToString()
    End Function

    ' ---------- 共通 ----------

    ''' <summary>拡張子(または中身)からSRT/ASSを判定して読む。</summary>
    Public Function ParseAuto(text As String, Optional fileName As String = "") As ParseResult
        Dim ext = If(fileName, "").ToLowerInvariant()
        If ext.EndsWith(".ass") OrElse ext.EndsWith(".ssa") Then Return ParseAss(text)
        If ext.EndsWith(".srt") Then Return ParseSrt(text)
        If text IsNot Nothing AndAlso text.Contains("[Events]") Then Return ParseAss(text)
        Return ParseSrt(text)
    End Function

    ''' <summary>ファイルから読む(UTF-8/BOM対応。Whisper等の出力はUTF-8前提)。</summary>
    Public Function LoadFile(path As String) As ParseResult
        Dim bytes = IO.File.ReadAllBytes(path)
        Dim text As String
        Dim decodeWarning As String = ""
        If bytes.Length >= 3 AndAlso bytes(0) = &HEF AndAlso bytes(1) = &HBB AndAlso bytes(2) = &HBF Then
            text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
        Else
            Try
                text = New UTF8Encoding(False, True).GetString(bytes)
            Catch
                text = Encoding.UTF8.GetString(bytes)
                decodeWarning = "UTF-8として読めない文字がありました。Shift_JIS等の場合はUTF-8に変換してから開いてください。"
            End Try
        End If
        Dim result = ParseAuto(text, path)
        If decodeWarning <> "" Then result.Warnings.Insert(0, decodeWarning)
        Return result
    End Function

    ''' <summary>UTF-8 BOM付きで書く(YouTube/各種プレイヤーで文字化けしにくい)。</summary>
    Public Sub SaveTextFile(path As String, text As String)
        Dim dir = IO.Path.GetDirectoryName(IO.Path.GetFullPath(path))
        IO.Directory.CreateDirectory(dir)
        IO.File.WriteAllText(path, text, New UTF8Encoding(True))
    End Sub

End Module
