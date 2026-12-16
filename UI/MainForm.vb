Imports System.IO
Imports System.Windows.Forms

''' <summary>
''' メイン画面(無料版)。有料版はこの画面を継承し、辞書パック・自動育成・
''' 一括処理のUIを追加する(有料機能の実装は有料版側にのみある)。
''' </summary>
Public Class MainForm
    Inherits Form

    ''' <summary>字幕本文が手作業で修正されたときに発生する(修正前, 修正後)。</summary>
    Public Event CueTextEdited(beforeText As String, afterText As String)

    ''' <summary>字幕行がクリックされたときに発生する(有料版の区間再生用)。</summary>
    Public Event CueRowClicked(cue As SubtitleCue)

    Protected _settings As AppSettings
    Protected _doc As New SubtitleDocument()
    Protected _entries As New List(Of DictionaryEntry)
    Protected _currentPath As String = ""

    Protected _extraToolbar As FlowLayoutPanel
    Protected _tabControl As TabControl
    Protected _editionNotice As Label

    Private _cueGrid As DataGridView
    Private _dictGrid As DataGridView
    Private _checkList As ListBox
    Private _checkSummary As Label
    Private _statusLabel As ToolStripStatusLabel
    Private _issues As New List(Of CheckIssue)

    Private _numMaxChars As NumericUpDown
    Private _numMaxLines As NumericUpDown
    Private _numMinDuration As NumericUpDown
    Private _numMaxDuration As NumericUpDown
    Private _numMaxCps As NumericUpDown
    Private _chkFullwidthAlnum As CheckBox
    Private _chkTrimSpaces As CheckBox
    Private _chkCollapseSpaces As CheckBox
    Private _chkFullwidthExcl As CheckBox
    Private _txtAssFont As TextBox
    Private _numAssFontSize As NumericUpDown
    Private _numAssMarginV As NumericUpDown

    Private _loadingGrid As Boolean = False

    Public Sub New()
        _settings = SettingsStore.LoadSettings(SettingsStore.DefaultSettingsPath())
        _entries = SettingsStore.LoadDictionary(SettingsStore.DefaultDictionaryPath())
        BuildUi()
        RefreshDictionaryGrid()
        SetStatus("字幕ファイル(SRT/ASS)を開くか、ドラッグ&ドロップしてください。")
    End Sub

    ' ---------- UI構築 ----------

    Private Sub BuildUi()
        Text = $"字幕辞書工房 ({EditionGate.DisplayName})"
        Width = 1180
        Height = 720
        MinimumSize = New Drawing.Size(900, 560)
        StartPosition = FormStartPosition.CenterScreen
        AllowDrop = True
        AddHandler DragEnter, AddressOf HandleDragEnter
        AddHandler DragDrop, AddressOf HandleDragDrop
        AddHandler FormClosing, Sub() SaveAllSettings()

        Dim root As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 4}
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        root.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        root.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Controls.Add(root)

        Dim toolbar As New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .AutoSize = True, .Padding = New Padding(6, 6, 6, 0)}
        toolbar.Controls.Add(MakeButton("字幕を開く", AddressOf OnOpenClicked))
        toolbar.Controls.Add(MakeButton("辞書を適用", AddressOf OnApplyDictionaryClicked))
        toolbar.Controls.Add(MakeButton("表記統一", AddressOf OnApplyNotationClicked))
        toolbar.Controls.Add(MakeButton("チェック", AddressOf OnCheckClicked))
        toolbar.Controls.Add(MakeButton("SRT書き出し", AddressOf OnExportSrtClicked))
        toolbar.Controls.Add(MakeButton("ASS書き出し", AddressOf OnExportAssClicked))
        If Not EditionGate.IsPro Then
            toolbar.Controls.Add(MakeButton("有料版の案内", AddressOf OnProNoticeClicked))
        End If
        root.Controls.Add(toolbar, 0, 0)

        _extraToolbar = New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .AutoSize = True, .Padding = New Padding(6, 0, 6, 0),
            .Visible = False}
        root.Controls.Add(_extraToolbar, 0, 1)

        Dim split As New SplitContainer With {
            .Dock = DockStyle.Fill, .SplitterDistance = 660}
        root.Controls.Add(split, 0, 2)
        ' 高DPI環境では初期SplitterDistanceが実寸とずれて右ペインが
        ' 狭くなるため、表示後に右ペイン幅を確保し直す。
        ' MinSizeは初期幅が小さい構築時に設定すると例外になるためここで設定する。
        AddHandler Shown, Sub()
                              Try
                                  split.Panel1MinSize = 420
                                  split.Panel2MinSize = 360
                                  Dim target = split.Width - 400
                                  If target > split.Panel1MinSize Then
                                      split.SplitterDistance = target
                                  End If
                              Catch
                                  ' 幅が足りない環境では既定のまま使う
                              End Try
                          End Sub

        _cueGrid = New DataGridView With {
            .Dock = DockStyle.Fill, .AllowUserToAddRows = False,
            .AllowUserToDeleteRows = False, .RowHeadersVisible = False,
            .SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            .AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells}
        _cueGrid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "Index", .HeaderText = "#", .Width = 44, .ReadOnly = True})
        _cueGrid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "Start", .HeaderText = "開始", .Width = 112})
        _cueGrid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "End", .HeaderText = "終了", .Width = 112})
        Dim textCol As New DataGridViewTextBoxColumn With {
            .Name = "Text", .HeaderText = "字幕テキスト(直接編集できます)",
            .AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill}
        textCol.DefaultCellStyle.WrapMode = DataGridViewTriState.True
        _cueGrid.Columns.Add(textCol)
        AddHandler _cueGrid.CellClick, AddressOf OnCueCellClick
        AddHandler _cueGrid.CellEndEdit, AddressOf OnCueCellEndEdit
        AddHandler _cueGrid.EditingControlShowing, AddressOf OnCueEditingControlShowing
        split.Panel1.Controls.Add(_cueGrid)

        _tabControl = New TabControl With {.Dock = DockStyle.Fill}
        split.Panel2.Controls.Add(_tabControl)
        _tabControl.TabPages.Add(BuildDictionaryTab())
        _tabControl.TabPages.Add(BuildCheckTab())
        _tabControl.TabPages.Add(BuildSettingsTab())

        _editionNotice = New Label With {
            .Dock = DockStyle.Fill, .AutoSize = True, .Padding = New Padding(8, 2, 8, 4),
            .Text = If(EditionGate.IsPro, "",
                "無料版: 手動登録した辞書の適用と基本チェック、SRT/ASS入出力(1ファイル)。" &
                "辞書の自動育成・チャンネル別辞書パック・複数ファイル一括処理は有料版の機能です。")}
        root.Controls.Add(_editionNotice, 0, 3)

        Dim status As New StatusStrip()
        _statusLabel = New ToolStripStatusLabel("準備完了")
        status.Items.Add(_statusLabel)
        Controls.Add(status)
    End Sub

    Protected Function MakeButton(text As String, handler As EventHandler) As Button
        Dim btn As New Button With {.Text = text, .AutoSize = True, .Margin = New Padding(0, 0, 6, 6)}
        AddHandler btn.Click, handler
        Return btn
    End Function

    Private Function BuildDictionaryTab() As TabPage
        Dim page As New TabPage("固有名詞辞書")
        Dim layout As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3}
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        page.Controls.Add(layout)

        Dim note As New Label With {
            .Dock = DockStyle.Fill, .AutoSize = True, .Padding = New Padding(6),
            .Text = "誤変換→正表記を登録して「辞書を適用」を押すと一括修正します。" &
                    "長い誤変換が優先され、英数字だけの語は単語境界を見ます。"}
        layout.Controls.Add(note, 0, 0)

        _dictGrid = New DataGridView With {
            .Dock = DockStyle.Fill, .AllowUserToAddRows = True,
            .AllowUserToDeleteRows = True, .RowHeadersVisible = False}
        _dictGrid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "Wrong", .HeaderText = "誤変換", .Width = 120})
        _dictGrid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "Correct", .HeaderText = "正表記", .Width = 120})
        _dictGrid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "Note", .HeaderText = "メモ", .AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill})
        AddHandler _dictGrid.CellEndEdit, Sub() SaveDictionary()
        AddHandler _dictGrid.UserDeletedRow, Sub() SaveDictionary()
        layout.Controls.Add(_dictGrid, 0, 1)

        Dim hint As New Label With {
            .Dock = DockStyle.Fill, .AutoSize = True, .Padding = New Padding(6),
            .Text = "行の削除は行を選んでDeleteキー。辞書は自動で保存されます。"}
        layout.Controls.Add(hint, 0, 2)
        Return page
    End Function

    Private Function BuildCheckTab() As TabPage
        Dim page As New TabPage("チェック結果")
        Dim layout As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3}
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        page.Controls.Add(layout)
        _checkSummary = New Label With {
            .Dock = DockStyle.Fill, .AutoSize = True, .Padding = New Padding(6),
            .Text = "「チェック」を押すと、表示時間と文字数から品質スコアも出します。"}
        layout.Controls.Add(_checkSummary, 0, 0)
        _checkList = New ListBox With {.Dock = DockStyle.Fill}
        AddHandler _checkList.DoubleClick, AddressOf OnCheckListDoubleClick
        layout.Controls.Add(_checkList, 0, 1)
        layout.Controls.Add(New Label With {
            .Dock = DockStyle.Fill, .AutoSize = True, .Padding = New Padding(6),
            .Text = "指摘をダブルクリックすると該当字幕へ移動します。"}, 0, 2)
        Return page
    End Function

    Private Function BuildSettingsTab() As TabPage
        Dim page As New TabPage("設定")
        Dim layout As New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .FlowDirection = FlowDirection.TopDown,
            .WrapContents = False, .AutoScroll = True, .Padding = New Padding(8)}
        page.Controls.Add(layout)

        _numMaxChars = AddNumber(layout, "1行の最大文字数", 5, 60, _settings.MaxCharsPerLine)
        _numMaxLines = AddNumber(layout, "最大行数", 1, 4, _settings.MaxLines)
        _numMinDuration = AddNumber(layout, "最短表示時間(ms)", 0, 5000, CInt(_settings.MinDurationMs))
        _numMaxDuration = AddNumber(layout, "最長表示時間(ms、0で無効)", 0, 30000, CInt(_settings.MaxDurationMs))
        _numMaxCps = AddNumber(layout, "最大文字数/秒(0で無効)", 0, 40, CInt(_settings.MaxCharsPerSecond))
        _chkFullwidthAlnum = AddCheck(layout, "表記統一: 全角英数字を半角にする", _settings.FullwidthAlnumToHalf)
        _chkTrimSpaces = AddCheck(layout, "表記統一: 行頭・行末の空白を除く", _settings.TrimLineSpaces)
        _chkCollapseSpaces = AddCheck(layout, "表記統一: 連続空白を1つにまとめる", _settings.CollapseSpaces)
        _chkFullwidthExcl = AddCheck(layout, "表記統一: 全角!と?を半角にする", _settings.FullwidthExclamationToHalf)

        layout.Controls.Add(New Label With {.Text = "ASS書き出し(焼き込み用)", .AutoSize = True,
                                            .Margin = New Padding(0, 10, 0, 4)})
        Dim fontRow As New FlowLayoutPanel With {.AutoSize = True}
        fontRow.Controls.Add(New Label With {.Text = "フォント名", .AutoSize = True,
                                             .Margin = New Padding(0, 6, 6, 0)})
        _txtAssFont = New TextBox With {.Text = _settings.AssFontName, .Width = 180}
        fontRow.Controls.Add(_txtAssFont)
        layout.Controls.Add(fontRow)
        _numAssFontSize = AddNumber(layout, "文字サイズ(1920x1080基準)", 20, 120, _settings.AssFontSize)
        _numAssMarginV = AddNumber(layout, "下余白(px)", 0, 300, _settings.AssMarginV)
        Return page
    End Function

    Private Function AddNumber(parent As Control, label As String,
                               min As Integer, max As Integer, value As Integer) As NumericUpDown
        Dim row As New FlowLayoutPanel With {.AutoSize = True}
        row.Controls.Add(New Label With {.Text = label, .AutoSize = True,
                                         .Margin = New Padding(0, 6, 6, 0), .Width = 210})
        Dim num As New NumericUpDown With {
            .Minimum = min, .Maximum = max,
            .Value = Math.Max(min, Math.Min(max, value)), .Width = 90}
        row.Controls.Add(num)
        parent.Controls.Add(row)
        Return num
    End Function

    Private Function AddCheck(parent As Control, label As String, value As Boolean) As CheckBox
        Dim chk As New CheckBox With {.Text = label, .Checked = value, .AutoSize = True,
                                      .Margin = New Padding(0, 4, 0, 0)}
        parent.Controls.Add(chk)
        Return chk
    End Function

    ' ---------- 設定・辞書の同期 ----------

    Protected Sub SyncSettingsFromUi()
        _settings.MaxCharsPerLine = CInt(_numMaxChars.Value)
        _settings.MaxLines = CInt(_numMaxLines.Value)
        _settings.MinDurationMs = CLng(_numMinDuration.Value)
        _settings.MaxDurationMs = CLng(_numMaxDuration.Value)
        _settings.MaxCharsPerSecond = CDbl(_numMaxCps.Value)
        _settings.FullwidthAlnumToHalf = _chkFullwidthAlnum.Checked
        _settings.TrimLineSpaces = _chkTrimSpaces.Checked
        _settings.CollapseSpaces = _chkCollapseSpaces.Checked
        _settings.FullwidthExclamationToHalf = _chkFullwidthExcl.Checked
        _settings.AssFontName = _txtAssFont.Text.Trim()
        If _settings.AssFontName = "" Then _settings.AssFontName = "Yu Gothic UI"
        _settings.AssFontSize = CInt(_numAssFontSize.Value)
        _settings.AssMarginV = CInt(_numAssMarginV.Value)
    End Sub

    Protected Sub SaveAllSettings()
        SyncSettingsFromUi()
        SettingsStore.SaveSettings(SettingsStore.DefaultSettingsPath(), _settings)
        SaveDictionary()
    End Sub

    ''' <summary>辞書の保存先。無料版は単一辞書、有料版は選択中パックへ保存する。</summary>
    Protected Overridable Sub SaveDictionary()
        SyncEntriesFromGrid()
        SettingsStore.SaveDictionary(SettingsStore.DefaultDictionaryPath(), _entries)
    End Sub

    Protected Sub SyncEntriesFromGrid()
        Dim list As New List(Of DictionaryEntry)
        For Each row As DataGridViewRow In _dictGrid.Rows
            If row.IsNewRow Then Continue For
            Dim wrong = CellText(row, "Wrong").Trim()
            Dim correct = CellText(row, "Correct").Trim()
            If wrong = "" AndAlso correct = "" Then Continue For
            list.Add(New DictionaryEntry With {
                .Wrong = wrong, .Correct = correct, .Note = CellText(row, "Note").Trim()})
        Next
        _entries = list
    End Sub

    Protected Sub RefreshDictionaryGrid()
        _loadingGrid = True
        _dictGrid.Rows.Clear()
        For Each e In _entries
            _dictGrid.Rows.Add(e.Wrong, e.Correct, e.Note)
        Next
        _loadingGrid = False
    End Sub

    ''' <summary>現在有効な辞書(画面の編集内容を含む)。</summary>
    Protected Function ActiveEntries() As List(Of DictionaryEntry)
        SyncEntriesFromGrid()
        Return _entries
    End Function

    Private Function CellText(row As DataGridViewRow, column As String) As String
        Dim v = row.Cells(column).Value
        Return If(v Is Nothing, "", v.ToString())
    End Function

    Protected Sub SetStatus(text As String)
        If _statusLabel IsNot Nothing Then _statusLabel.Text = text
    End Sub

    ' ---------- 字幕の表示・編集 ----------

    Protected Sub RefreshCueGrid()
        _loadingGrid = True
        _cueGrid.Rows.Clear()
        For Each cue In _doc.Cues
            _cueGrid.Rows.Add(cue.Index, SubtitleIO.FormatSrtTime(cue.StartMs),
                              SubtitleIO.FormatSrtTime(cue.EndMs), cue.Text)
        Next
        _loadingGrid = False
    End Sub

    Private Sub OnCueEditingControlShowing(sender As Object, e As DataGridViewEditingControlShowingEventArgs)
        If _cueGrid.CurrentCell IsNot Nothing AndAlso
           _cueGrid.Columns(_cueGrid.CurrentCell.ColumnIndex).Name = "Text" Then
            Dim tb = TryCast(e.Control, TextBox)
            If tb IsNot Nothing Then
                tb.Multiline = True
                tb.AcceptsReturn = True
                tb.ScrollBars = ScrollBars.Vertical
            End If
        End If
    End Sub

    Private Sub OnCueCellClick(sender As Object, e As DataGridViewCellEventArgs)
        If _loadingGrid OrElse e.RowIndex < 0 OrElse e.RowIndex >= _doc.Cues.Count Then Return
        RaiseEvent CueRowClicked(_doc.Cues(e.RowIndex))
    End Sub

    Private Sub OnCueCellEndEdit(sender As Object, e As DataGridViewCellEventArgs)
        If _loadingGrid OrElse e.RowIndex < 0 OrElse e.RowIndex >= _doc.Cues.Count Then Return
        Dim cue = _doc.Cues(e.RowIndex)
        Dim column = _cueGrid.Columns(e.ColumnIndex).Name
        Dim value = CellText(_cueGrid.Rows(e.RowIndex), column)
        Select Case column
            Case "Start", "End"
                Dim parsed = SubtitleIO.ParseTimestamp(value)
                If Not parsed.HasValue Then
                    MessageBox.Show("時刻の形式が正しくありません(例: 00:01:23,456)。",
                                    "入力エラー", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                ElseIf column = "Start" Then
                    cue.StartMs = parsed.Value
                Else
                    cue.EndMs = parsed.Value
                End If
                _loadingGrid = True
                _cueGrid.Rows(e.RowIndex).Cells("Start").Value = SubtitleIO.FormatSrtTime(cue.StartMs)
                _cueGrid.Rows(e.RowIndex).Cells("End").Value = SubtitleIO.FormatSrtTime(cue.EndMs)
                _loadingGrid = False
            Case "Text"
                Dim after = value.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
                If after <> cue.Text Then
                    Dim before = cue.Text
                    cue.Text = after
                    RaiseEvent CueTextEdited(before, after)
                End If
        End Select
    End Sub

    ' ---------- 操作 ----------

    Protected Function EnsureDocument() As Boolean
        If _doc.Cues.Count = 0 Then
            MessageBox.Show("先に字幕ファイル(SRT/ASS)を開いてください。",
                            "字幕辞書工房", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return False
        End If
        Return True
    End Function

    Protected Sub LoadSubtitleFile(path As String)
        Try
            Dim result = SubtitleIO.LoadFile(path)
            _doc = result.Document
            _currentPath = path
            _settings.LastFolder = IO.Path.GetDirectoryName(path)
            RefreshCueGrid()
            _checkList.Items.Clear()
            Dim msg = $"{IO.Path.GetFileName(path)} を読み込みました(字幕{_doc.Cues.Count}件)。"
            If result.HasWarnings Then
                msg &= $"{vbLf}警告:{vbLf}" & String.Join(vbLf, result.Warnings.Take(10))
            End If
            SetStatus(msg.Replace(vbLf, " "))
            If result.HasWarnings Then
                MessageBox.Show(msg, "読み込み結果", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End If
        Catch ex As Exception
            MessageBox.Show($"読み込めませんでした。{vbLf}{ex.Message}",
                            "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error)
        End Try
    End Sub

    Private Sub OnOpenClicked(sender As Object, e As EventArgs)
        Using dlg As New OpenFileDialog With {
            .Filter = "字幕ファイル (*.srt;*.ass)|*.srt;*.ass|すべてのファイル (*.*)|*.*",
            .Title = "字幕ファイルを開く"}
            If _settings.LastFolder <> "" AndAlso Directory.Exists(_settings.LastFolder) Then
                dlg.InitialDirectory = _settings.LastFolder
            End If
            If dlg.ShowDialog(Me) = DialogResult.OK Then LoadSubtitleFile(dlg.FileName)
        End Using
    End Sub

    Private Sub OnApplyDictionaryClicked(sender As Object, e As EventArgs)
        If Not EnsureDocument() Then Return
        Dim entries = ActiveEntries()
        If DictionaryEngine.NormalizeEntries(entries).Count = 0 Then
            MessageBox.Show("辞書が空です。右の「固有名詞辞書」タブで誤変換→正表記を登録してください。",
                            "字幕辞書工房", MessageBoxButtons.OK, MessageBoxIcon.Information)
            _tabControl.SelectedIndex = 0
            Return
        End If
        Dim preview = DictionaryEngine.BuildPreview(_doc, entries)
        If preview.Items.Count = 0 Then
            MessageBox.Show("辞書で変わる字幕はありませんでした。",
                            "辞書を適用", MessageBoxButtons.OK, MessageBoxIcon.Information)
            SetStatus("辞書適用: 変わる字幕はありませんでした。")
            Return
        End If
        Using form As New DictionaryPreviewForm(preview)
            If form.ShowDialog(Me) <> DialogResult.OK Then
                SetStatus("辞書適用をキャンセルしました(字幕は変わっていません)。")
                Return
            End If
        End Using
        Dim report = DictionaryEngine.ApplyPreview(_doc, preview)
        RefreshCueGrid()
        SaveDictionary()
        SetStatus($"辞書適用: {report.Summary()}")
        MessageBox.Show(report.Summary(), "辞書を適用",
                        MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub

    Private Sub OnApplyNotationClicked(sender As Object, e As EventArgs)
        If Not EnsureDocument() Then Return
        SyncSettingsFromUi()
        Dim changed = DictionaryEngine.ApplyNotationToDocument(_doc, _settings.ToNotationRules())
        RefreshCueGrid()
        SetStatus($"表記統一: {changed}件の字幕を整えました。")
    End Sub

    Protected Sub RunCheck()
        SyncSettingsFromUi()
        _issues = SubtitleChecker.Check(_doc, _settings.ToCheckOptions())
        _checkList.Items.Clear()
        For Each issue In _issues
            _checkList.Items.Add(issue.ToString())
        Next
        If _issues.Count = 0 Then _checkList.Items.Add("指摘はありません。")
        Dim quality = SubtitleChecker.ComputeQuality(_doc, _settings.ToCheckOptions(), _issues)
        If _checkSummary IsNot Nothing Then _checkSummary.Text = quality.Summary()
        _tabControl.SelectedIndex = 1
        SetStatus($"チェック完了: 字幕{_doc.Cues.Count}件 / 指摘{_issues.Count}件 / {quality.Summary()}")
    End Sub

    Private Sub OnCheckClicked(sender As Object, e As EventArgs)
        If Not EnsureDocument() Then Return
        RunCheck()
    End Sub

    Private Sub OnCheckListDoubleClick(sender As Object, e As EventArgs)
        Dim i = _checkList.SelectedIndex
        If i < 0 OrElse i >= _issues.Count Then Return
        Dim rowIndex = _issues(i).CueIndex - 1
        If rowIndex >= 0 AndAlso rowIndex < _cueGrid.Rows.Count Then
            _cueGrid.ClearSelection()
            _cueGrid.Rows(rowIndex).Selected = True
            _cueGrid.CurrentCell = _cueGrid.Rows(rowIndex).Cells("Text")
            _cueGrid.FirstDisplayedScrollingRowIndex = rowIndex
        End If
    End Sub

    Private Sub ExportSubtitle(isAss As Boolean)
        If Not EnsureDocument() Then Return
        SyncSettingsFromUi()
        Dim ext = If(isAss, ".ass", ".srt")
        Using dlg As New SaveFileDialog With {
            .Filter = If(isAss, "ASS字幕 (*.ass)|*.ass", "SRT字幕 (*.srt)|*.srt"),
            .Title = If(isAss, "ASS書き出し(焼き込み用)", "SRT書き出し(YouTube字幕用)")}
            If _currentPath <> "" Then
                dlg.InitialDirectory = IO.Path.GetDirectoryName(_currentPath)
                dlg.FileName = IO.Path.GetFileNameWithoutExtension(_currentPath) & "_修正済み" & ext
            End If
            If dlg.ShowDialog(Me) <> DialogResult.OK Then Return
            Try
                Dim text = If(isAss, SubtitleIO.ToAss(_doc, _settings.ToAssStyle()),
                              SubtitleIO.ToSrt(_doc))
                SubtitleIO.SaveTextFile(dlg.FileName, text)
                SetStatus($"書き出しました: {dlg.FileName}")
            Catch ex As Exception
                MessageBox.Show($"書き出せませんでした。{vbLf}{ex.Message}",
                                "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error)
            End Try
        End Using
    End Sub

    Private Sub OnExportSrtClicked(sender As Object, e As EventArgs)
        ExportSubtitle(False)
    End Sub

    Private Sub OnExportAssClicked(sender As Object, e As EventArgs)
        ExportSubtitle(True)
    End Sub

    Private Sub OnProNoticeClicked(sender As Object, e As EventArgs)
        MessageBox.Show(
            "有料版(BOOTHで販売予定)では、次の機能が使えます。" & vbLf & vbLf &
            "・辞書の自動育成: 手作業の修正履歴から「誤変換→正表記」候補を学習して提案・登録" & vbLf &
            "・チャンネル別辞書パック: 辞書の切り替え、書き出し/読み込み" & vbLf &
            "・複数ファイル一括処理: フォルダ内の字幕をまとめて校正・書き出し" & vbLf & vbLf &
            "無料版で登録した辞書と設定は、有料版でもそのまま使えます。",
            "有料版の案内", MessageBoxButtons.OK, MessageBoxIcon.Information)
    End Sub

    Private Sub HandleDragEnter(sender As Object, e As DragEventArgs)
        If e.Data.GetDataPresent(DataFormats.FileDrop) Then
            e.Effect = DragDropEffects.Copy
        End If
    End Sub

    Private Sub HandleDragDrop(sender As Object, e As DragEventArgs)
        Dim files = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
        If files IsNot Nothing AndAlso files.Length > 0 Then LoadSubtitleFile(files(0))
    End Sub

End Class

''' <summary>
''' 辞書一括適用前の差分プレビュー。字幕ごとにチェックを外して除外できる。
''' </summary>
Public Class DictionaryPreviewForm
    Inherits Form

    Private ReadOnly _preview As DictionaryPreview
    Private ReadOnly _grid As DataGridView
    Private ReadOnly _summaryLabel As Label

    Public Sub New(preview As DictionaryPreview)
        _preview = preview
        Text = "辞書適用のプレビュー"
        Width = 860
        Height = 560
        MinimumSize = New Drawing.Size(640, 420)
        StartPosition = FormStartPosition.CenterParent

        Dim layout As New TableLayoutPanel With {
            .Dock = DockStyle.Fill, .ColumnCount = 1, .RowCount = 3, .Padding = New Padding(10)}
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Controls.Add(layout)

        _summaryLabel = New Label With {.Dock = DockStyle.Fill, .AutoSize = True}
        layout.Controls.Add(_summaryLabel, 0, 0)

        _grid = New DataGridView With {
            .Dock = DockStyle.Fill, .AllowUserToAddRows = False,
            .AllowUserToDeleteRows = False, .RowHeadersVisible = False,
            .AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells}
        _grid.Columns.Add(New DataGridViewCheckBoxColumn With {
            .Name = "Included", .HeaderText = "適用", .Width = 52})
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "Index", .HeaderText = "#", .Width = 48, .ReadOnly = True})
        Dim beforeCol As New DataGridViewTextBoxColumn With {
            .Name = "Before", .HeaderText = "修正前", .ReadOnly = True, .Width = 300}
        beforeCol.DefaultCellStyle.WrapMode = DataGridViewTriState.True
        _grid.Columns.Add(beforeCol)
        Dim afterCol As New DataGridViewTextBoxColumn With {
            .Name = "After", .HeaderText = "修正後", .ReadOnly = True,
            .AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill}
        afterCol.DefaultCellStyle.WrapMode = DataGridViewTriState.True
        _grid.Columns.Add(afterCol)
        _grid.Columns.Add(New DataGridViewTextBoxColumn With {
            .Name = "Count", .HeaderText = "か所", .Width = 56, .ReadOnly = True})
        For Each item In _preview.Items
            _grid.Rows.Add(item.Included, item.CueIndex, item.BeforeText,
                           item.AfterText, item.ReplacementCount)
        Next
        AddHandler _grid.CellValueChanged, AddressOf OnGridCellValueChanged
        AddHandler _grid.CurrentCellDirtyStateChanged,
            Sub()
                If _grid.IsCurrentCellDirty Then _grid.CommitEdit(DataGridViewDataErrorContexts.Commit)
            End Sub
        layout.Controls.Add(_grid, 0, 1)

        Dim buttons As New FlowLayoutPanel With {
            .Dock = DockStyle.Fill, .AutoSize = True}
        Dim allButton As New Button With {.Text = "すべて適用", .AutoSize = True}
        AddHandler allButton.Click, Sub() SetAllIncluded(True)
        Dim noneButton As New Button With {.Text = "すべて除外", .AutoSize = True}
        AddHandler noneButton.Click, Sub() SetAllIncluded(False)
        Dim ok As New Button With {.Text = "チェックした字幕に適用", .AutoSize = True,
                                   .DialogResult = DialogResult.OK}
        Dim cancel As New Button With {.Text = "キャンセル", .AutoSize = True,
                                       .DialogResult = DialogResult.Cancel}
        buttons.Controls.Add(allButton)
        buttons.Controls.Add(noneButton)
        buttons.Controls.Add(ok)
        buttons.Controls.Add(cancel)
        layout.Controls.Add(buttons, 0, 2)
        AcceptButton = ok
        CancelButton = cancel
        UpdateSummary()
    End Sub

    Private Sub OnGridCellValueChanged(sender As Object, e As DataGridViewCellEventArgs)
        If e.RowIndex < 0 OrElse e.RowIndex >= _preview.Items.Count Then Return
        If _grid.Columns(e.ColumnIndex).Name <> "Included" Then Return
        Dim value = _grid.Rows(e.RowIndex).Cells("Included").Value
        _preview.Items(e.RowIndex).Included = (value IsNot Nothing AndAlso CBool(value))
        UpdateSummary()
    End Sub

    Private Sub SetAllIncluded(included As Boolean)
        For i As Integer = 0 To _preview.Items.Count - 1
            _preview.Items(i).Included = included
            _grid.Rows(i).Cells("Included").Value = included
        Next
        UpdateSummary()
    End Sub

    Private Sub UpdateSummary()
        _summaryLabel.Text =
            $"{_preview.Summary()} チェックを外した字幕は適用しません。" & vbLf &
            $"適用予定: {_preview.IncludedCues}件の字幕 / {_preview.IncludedReplacements}か所"
    End Sub

End Class
