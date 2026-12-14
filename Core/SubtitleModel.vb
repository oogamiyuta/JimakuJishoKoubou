Imports System.Globalization

''' <summary>字幕1件(1キュー)。時刻はミリ秒で保持する。</summary>
Public Class SubtitleCue
    ''' <summary>ファイル内での通し番号(1始まり。読み込み時に振り直す)。</summary>
    Public Property Index As Integer
    Public Property StartMs As Long
    Public Property EndMs As Long
    ''' <summary>本文。複数行は vbLf 区切り。</summary>
    Public Property Text As String = ""
    ''' <summary>ASSのスタイル名(SRTでは空)。</summary>
    Public Property StyleName As String = ""

    Public ReadOnly Property DurationMs As Long
        Get
            Return EndMs - StartMs
        End Get
    End Property

    Public Function Lines() As String()
        If Text Is Nothing Then Return New String() {""}
        Return Text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(vbLf)
    End Function

    ''' <summary>改行を除いた表示文字数(書記素単位)。</summary>
    Public Function CharCount() As Integer
        Dim total As Integer = 0
        For Each line In Lines()
            total += New StringInfo(line).LengthInTextElements
        Next
        Return total
    End Function

    Public Function Clone() As SubtitleCue
        Return New SubtitleCue With {
            .Index = Index, .StartMs = StartMs, .EndMs = EndMs,
            .Text = Text, .StyleName = StyleName}
    End Function
End Class

''' <summary>字幕ファイル1つ分。</summary>
Public Class SubtitleDocument
    Public Property Title As String = ""
    Public Property Cues As New List(Of SubtitleCue)

    Public Sub Renumber()
        For i As Integer = 0 To Cues.Count - 1
            Cues(i).Index = i + 1
        Next
    End Sub

    Public Function Clone() As SubtitleDocument
        Dim doc As New SubtitleDocument With {.Title = Title}
        For Each cue In Cues
            doc.Cues.Add(cue.Clone())
        Next
        Return doc
    End Function
End Class

''' <summary>読み込み結果。壊れたブロックは警告に残して読み飛ばす。</summary>
Public Class ParseResult
    Public Property Document As New SubtitleDocument
    Public Property Warnings As New List(Of String)

    Public ReadOnly Property HasWarnings As Boolean
        Get
            Return Warnings.Count > 0
        End Get
    End Property
End Class
