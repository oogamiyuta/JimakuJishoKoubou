Imports System.IO
Imports System.Text
Imports System.Text.Json

''' <summary>アプリ設定(チェック条件・表記統一・ASSの見た目)。無料版/有料版で共通。</summary>
Public Class AppSettings
    Public Property MaxCharsPerLine As Integer = 20
    Public Property MaxLines As Integer = 2
    Public Property MinDurationMs As Long = 800
    Public Property MaxDurationMs As Long = 7000
    Public Property MaxCharsPerSecond As Double = 16.0
    Public Property FullwidthAlnumToHalf As Boolean = True
    Public Property TrimLineSpaces As Boolean = True
    Public Property CollapseSpaces As Boolean = True
    Public Property FullwidthExclamationToHalf As Boolean = False
    Public Property AssFontName As String = "Yu Gothic UI"
    Public Property AssFontSize As Integer = 54
    Public Property AssMarginV As Integer = 40
    Public Property LastFolder As String = ""

    Public Function ToCheckOptions() As CheckOptions
        Return New CheckOptions With {
            .MaxCharsPerLine = MaxCharsPerLine, .MaxLines = MaxLines,
            .MinDurationMs = MinDurationMs, .MaxDurationMs = MaxDurationMs,
            .MaxCharsPerSecond = MaxCharsPerSecond}
    End Function

    Public Function ToNotationRules() As NotationRules
        Return New NotationRules With {
            .FullwidthAlnumToHalf = FullwidthAlnumToHalf,
            .TrimLineSpaces = TrimLineSpaces,
            .CollapseSpaces = CollapseSpaces,
            .FullwidthExclamationToHalf = FullwidthExclamationToHalf}
    End Function

    Public Function ToAssStyle() As AssStyleOptions
        Return New AssStyleOptions With {
            .FontName = AssFontName, .FontSize = AssFontSize, .MarginV = AssMarginV}
    End Function
End Class

''' <summary>設定と辞書の読み書き(%AppData%\JimakuJishoKoubou)。</summary>
Public Module SettingsStore

    Public ReadOnly JsonOptions As New JsonSerializerOptions With {
        .WriteIndented = True,
        .Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}

    Public Function SettingsDirectory() As String
        Return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "JimakuJishoKoubou")
    End Function

    Public Function DefaultSettingsPath() As String
        Return Path.Combine(SettingsDirectory(), "settings.json")
    End Function

    Public Function DefaultDictionaryPath() As String
        Return Path.Combine(SettingsDirectory(), "dictionary.json")
    End Function

    Public Function LoadSettings(path As String) As AppSettings
        Try
            If File.Exists(path) Then
                Dim loaded = JsonSerializer.Deserialize(Of AppSettings)(
                    File.ReadAllText(path, Encoding.UTF8), JsonOptions)
                If loaded IsNot Nothing Then Return loaded
            End If
        Catch
            ' 壊れた設定は既定に戻す
        End Try
        Return New AppSettings()
    End Function

    Public Sub SaveSettings(path As String, settings As AppSettings)
        SaveJson(path, settings)
    End Sub

    Public Function LoadDictionary(path As String) As List(Of DictionaryEntry)
        Try
            If File.Exists(path) Then
                Dim loaded = JsonSerializer.Deserialize(Of List(Of DictionaryEntry))(
                    File.ReadAllText(path, Encoding.UTF8), JsonOptions)
                If loaded IsNot Nothing Then Return loaded
            End If
        Catch
            ' 壊れた辞書は空に戻す
        End Try
        Return New List(Of DictionaryEntry)
    End Function

    Public Sub SaveDictionary(path As String, entries As List(Of DictionaryEntry))
        SaveJson(path, entries)
    End Sub

    Public Sub SaveJson(Of T)(path As String, value As T)
        Directory.CreateDirectory(IO.Path.GetDirectoryName(IO.Path.GetFullPath(path)))
        File.WriteAllText(path, JsonSerializer.Serialize(value, JsonOptions),
                          New UTF8Encoding(False))
    End Sub

End Module
