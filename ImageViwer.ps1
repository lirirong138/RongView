Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase, System.Windows.Forms

$ErrorActionPreference = "Stop"

$SupportedExtensions = @(
    ".bmp", ".dib", ".gif", ".ico", ".jfif", ".jpeg", ".jpg",
    ".png", ".tif", ".tiff", ".webp", ".wdp", ".jxr"
)

$script:Files = New-Object System.Collections.Generic.List[string]
$script:CurrentIndex = -1
$script:Zoom = 1.0
$script:FitToWindow = $true
$script:Rotation = 0
$script:Bitmap = $null
$script:ImagePath = $null
$script:PanStart = $null
$script:IsPanning = $false
$script:SlideShow = $false

function New-Brush($hex) {
    return [System.Windows.Media.BrushConverter]::new().ConvertFromString($hex)
}

function Is-ImageFile([string]$path) {
    return $SupportedExtensions -contains ([System.IO.Path]::GetExtension($path).ToLowerInvariant())
}

function Format-Bytes([long]$bytes) {
    if ($bytes -ge 1GB) { return "{0:N2} GB" -f ($bytes / 1GB) }
    if ($bytes -ge 1MB) { return "{0:N2} MB" -f ($bytes / 1MB) }
    if ($bytes -ge 1KB) { return "{0:N2} KB" -f ($bytes / 1KB) }
    return "$bytes B"
}

function Refresh-Transform {
    if ($null -eq $script:Bitmap) { return }

    $Scale.ScaleX = $script:Zoom
    $Scale.ScaleY = $script:Zoom
    $Rotate.Angle = $script:Rotation
    $Image.RenderTransformOrigin = [System.Windows.Point]::new(0.5, 0.5)
    $StatusText.Text = "{0}  |  {1}%" -f ([System.IO.Path]::GetFileName($script:ImagePath)), [Math]::Round($script:Zoom * 100)
}

function Fit-Image {
    if ($null -eq $script:Bitmap) { return }
    $script:FitToWindow = $true
    $availableWidth = [Math]::Max($Viewer.ActualWidth - 28, 1)
    $availableHeight = [Math]::Max($Viewer.ActualHeight - 28, 1)
    $ratioX = $availableWidth / $script:Bitmap.PixelWidth
    $ratioY = $availableHeight / $script:Bitmap.PixelHeight
    $script:Zoom = [Math]::Min([Math]::Min($ratioX, $ratioY), 1.0)
    $Translate.X = 0
    $Translate.Y = 0
    Refresh-Transform
}

function Set-Zoom([double]$value) {
    if ($null -eq $script:Bitmap) { return }
    $script:FitToWindow = $false
    $script:Zoom = [Math]::Max(0.05, [Math]::Min($value, 12.0))
    Refresh-Transform
}

function Load-Folder([string]$folder, [string]$selectedPath) {
    $items = Get-ChildItem -LiteralPath $folder -File |
        Where-Object { Is-ImageFile $_.FullName } |
        Sort-Object Name

    if ($items.Count -eq 0) {
        [System.Windows.MessageBox]::Show("No supported images were found in this folder.", "ImageViwer") | Out-Null
        return
    }

    $script:Files.Clear()
    $FileList.Items.Clear()
    foreach ($item in $items) {
        [void]$script:Files.Add($item.FullName)
        [void]$FileList.Items.Add($item.Name)
    }

    $FolderText.Text = $folder
    $index = 0
    if ($selectedPath) {
        for ($i = 0; $i -lt $script:Files.Count; $i++) {
            if ([string]::Equals($script:Files[$i], $selectedPath, [System.StringComparison]::OrdinalIgnoreCase)) {
                $index = $i
                break
            }
        }
    }
    Show-Image $index
}

function Open-Path([string]$path) {
    if ([System.IO.Directory]::Exists($path)) {
        Load-Folder $path $null
        return
    }
    if (-not (Is-ImageFile $path)) {
        [System.Windows.MessageBox]::Show("This image format is not supported yet.", "ImageViwer") | Out-Null
        return
    }
    Load-Folder ([System.IO.Path]::GetDirectoryName($path)) $path
}

function Show-Image([int]$index) {
    if ($script:Files.Count -eq 0 -or $index -lt 0 -or $index -ge $script:Files.Count) { return }

    $path = $script:Files[$index]
    try {
        $stream = [System.IO.File]::Open($path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
        try {
            $bitmap = New-Object System.Windows.Media.Imaging.BitmapImage
            $bitmap.BeginInit()
            $bitmap.CacheOption = [System.Windows.Media.Imaging.BitmapCacheOption]::OnLoad
            $bitmap.StreamSource = $stream
            $bitmap.EndInit()
            $bitmap.Freeze()
        }
        finally {
            $stream.Dispose()
        }
    }
    catch {
        [System.Windows.MessageBox]::Show("Could not open image:`n$path`n`n$($_.Exception.Message)", "ImageViwer") | Out-Null
        return
    }

    $script:CurrentIndex = $index
    $script:ImagePath = $path
    $script:Bitmap = $bitmap
    $script:Rotation = 0
    $script:FitToWindow = $true
    $Image.Source = $bitmap
    $Window.Title = "{0} - ImageViwer" -f [System.IO.Path]::GetFileName($path)

    $FileList.SelectedIndex = $index
    $FileList.ScrollIntoView($FileList.Items[$index])

    $fileInfo = Get-Item -LiteralPath $path
    $InfoText.Text = "{0} / {1}`n{2} x {3}px`n{4}" -f (
        $index + 1),
        $script:Files.Count,
        $bitmap.PixelWidth,
        $bitmap.PixelHeight,
        (Format-Bytes $fileInfo.Length)

    Fit-Image
}

function Previous-Image {
    if ($script:Files.Count -gt 0) {
        Show-Image (($script:CurrentIndex - 1 + $script:Files.Count) % $script:Files.Count)
    }
}

function Next-Image {
    if ($script:Files.Count -gt 0) {
        Show-Image (($script:CurrentIndex + 1) % $script:Files.Count)
    }
}

function Choose-Image {
    $dialog = New-Object System.Windows.Forms.OpenFileDialog
    $dialog.Title = "Open image"
    $dialog.Filter = "Image files|*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.ico|All files|*.*"
    if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
        Open-Path $dialog.FileName
    }
}

function Choose-Folder {
    $dialog = New-Object System.Windows.Forms.FolderBrowserDialog
    $dialog.Description = "Choose image folder"
    if ($dialog.ShowDialog() -eq [System.Windows.Forms.DialogResult]::OK) {
        Load-Folder $dialog.SelectedPath $null
    }
}

function Toggle-Slideshow {
    $script:SlideShow = -not $script:SlideShow
    if ($script:SlideShow) {
        $StatusText.Text = "Slideshow running"
        $SlideTimer.Start()
    }
    else {
        $SlideTimer.Stop()
        Refresh-Transform
    }
}

function Delete-Current {
    if (-not $script:ImagePath) { return }
    $name = [System.IO.Path]::GetFileName($script:ImagePath)
    $result = [System.Windows.MessageBox]::Show("Delete this image?`n`n$name", "ImageViwer", "YesNo", "Warning")
    if ($result -ne "Yes") { return }

    try {
        Add-Type -AssemblyName Microsoft.VisualBasic
        [Microsoft.VisualBasic.FileIO.FileSystem]::DeleteFile(
            $script:ImagePath,
            [Microsoft.VisualBasic.FileIO.UIOption]::OnlyErrorDialogs,
            [Microsoft.VisualBasic.FileIO.RecycleOption]::SendToRecycleBin
        )
    }
    catch {
        [System.Windows.MessageBox]::Show("Delete failed:`n$($_.Exception.Message)", "ImageViwer") | Out-Null
        return
    }

    $removed = $script:CurrentIndex
    $script:Files.RemoveAt($removed)
    $FileList.Items.RemoveAt($removed)
    if ($script:Files.Count -gt 0) {
        Show-Image ([Math]::Min($removed, $script:Files.Count - 1))
    }
    else {
        $Image.Source = $null
        $script:Bitmap = $null
        $script:ImagePath = $null
        $InfoText.Text = "No images"
        $StatusText.Text = "No images"
    }
}

[xml]$xaml = @"
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="ImageViwer" Width="1180" Height="760" MinWidth="780" MinHeight="500"
        Background="#111318" WindowStartupLocation="CenterScreen">
    <Window.Resources>
        <Style TargetType="Button">
            <Setter Property="Margin" Value="4"/>
            <Setter Property="Padding" Value="10,6"/>
            <Setter Property="MinWidth" Value="42"/>
            <Setter Property="Foreground" Value="#EEF3FF"/>
            <Setter Property="Background" Value="#2A2F3A"/>
            <Setter Property="BorderBrush" Value="#3A4150"/>
            <Setter Property="FontFamily" Value="Segoe UI"/>
            <Setter Property="Cursor" Value="Hand"/>
        </Style>
        <Style TargetType="TextBlock">
            <Setter Property="FontFamily" Value="Segoe UI"/>
            <Setter Property="Foreground" Value="#DDE5F4"/>
        </Style>
    </Window.Resources>
    <DockPanel LastChildFill="True">
        <Border DockPanel.Dock="Top" Background="#20242D" Padding="6">
            <Grid>
                <StackPanel Orientation="Horizontal">
                    <Button x:Name="OpenButton" Content="Open" ToolTip="Ctrl+O"/>
                    <Button x:Name="FolderButton" Content="Folder" ToolTip="Ctrl+Shift+O"/>
                    <Button x:Name="PrevButton" Content="Prev" ToolTip="Left"/>
                    <Button x:Name="NextButton" Content="Next" ToolTip="Right"/>
                    <Button x:Name="FitButton" Content="Fit" ToolTip="Ctrl+0"/>
                    <Button x:Name="ActualButton" Content="100%" ToolTip="Ctrl+1"/>
                    <Button x:Name="ZoomOutButton" Content="-" ToolTip="-"/>
                    <Button x:Name="ZoomInButton" Content="+" ToolTip="+"/>
                    <Button x:Name="RotateLeftButton" Content="Left" ToolTip="["/>
                    <Button x:Name="RotateRightButton" Content="Right" ToolTip="]"/>
                    <Button x:Name="PlayButton" Content="Play" ToolTip="Space"/>
                    <Button x:Name="DeleteButton" Content="Delete" ToolTip="Delete"/>
                </StackPanel>
                <StackPanel Orientation="Horizontal" HorizontalAlignment="Right">
                    <Button x:Name="CopyButton" Content="Copy path"/>
                    <Button x:Name="FullButton" Content="Full" ToolTip="F11"/>
                </StackPanel>
            </Grid>
        </Border>

        <Border DockPanel.Dock="Bottom" Background="#20242D" Padding="10,6">
            <TextBlock x:Name="StatusText" Text="Ready"/>
        </Border>

        <Grid>
            <Grid.ColumnDefinitions>
                <ColumnDefinition Width="260"/>
                <ColumnDefinition Width="*"/>
            </Grid.ColumnDefinitions>

            <Border Grid.Column="0" Background="#20242D" BorderBrush="#303642" BorderThickness="0,0,1,0">
                <DockPanel>
                    <TextBlock x:Name="FolderText" DockPanel.Dock="Top" Text="No folder loaded"
                               Foreground="#8D98AB" TextTrimming="CharacterEllipsis" Padding="12,12,12,8"/>
                    <TextBlock x:Name="InfoText" DockPanel.Dock="Bottom" Text="Open an image to begin"
                               Foreground="#8D98AB" Padding="12" LineHeight="21"/>
                    <ListBox x:Name="FileList" Background="#181B22" Foreground="#DDE5F4"
                             BorderThickness="0" FontFamily="Segoe UI" FontSize="13"
                             Margin="10,0,10,6"/>
                </DockPanel>
            </Border>

            <ScrollViewer x:Name="Viewer" Grid.Column="1" Background="#111318"
                          HorizontalScrollBarVisibility="Auto" VerticalScrollBarVisibility="Auto">
                <Grid x:Name="ImageHost" MinWidth="1" MinHeight="1"
                      HorizontalAlignment="Center" VerticalAlignment="Center">
                    <Image x:Name="Image" Stretch="None" SnapsToDevicePixels="True"
                           RenderOptions.BitmapScalingMode="HighQuality">
                        <Image.RenderTransform>
                            <TransformGroup>
                                <ScaleTransform x:Name="Scale"/>
                                <RotateTransform x:Name="Rotate"/>
                                <TranslateTransform x:Name="Translate"/>
                            </TransformGroup>
                        </Image.RenderTransform>
                    </Image>
                </Grid>
            </ScrollViewer>
        </Grid>
    </DockPanel>
</Window>
"@

$reader = New-Object System.Xml.XmlNodeReader $xaml
$Window = [Windows.Markup.XamlReader]::Load($reader)

$OpenButton = $Window.FindName("OpenButton")
$FolderButton = $Window.FindName("FolderButton")
$PrevButton = $Window.FindName("PrevButton")
$NextButton = $Window.FindName("NextButton")
$FitButton = $Window.FindName("FitButton")
$ActualButton = $Window.FindName("ActualButton")
$ZoomOutButton = $Window.FindName("ZoomOutButton")
$ZoomInButton = $Window.FindName("ZoomInButton")
$RotateLeftButton = $Window.FindName("RotateLeftButton")
$RotateRightButton = $Window.FindName("RotateRightButton")
$PlayButton = $Window.FindName("PlayButton")
$DeleteButton = $Window.FindName("DeleteButton")
$CopyButton = $Window.FindName("CopyButton")
$FullButton = $Window.FindName("FullButton")
$FileList = $Window.FindName("FileList")
$FolderText = $Window.FindName("FolderText")
$InfoText = $Window.FindName("InfoText")
$StatusText = $Window.FindName("StatusText")
$Viewer = $Window.FindName("Viewer")
$Image = $Window.FindName("Image")
$Scale = $Window.FindName("Scale")
$Rotate = $Window.FindName("Rotate")
$Translate = $Window.FindName("Translate")

$SlideTimer = New-Object System.Windows.Threading.DispatcherTimer
$SlideTimer.Interval = [TimeSpan]::FromSeconds(3)
$SlideTimer.Add_Tick({ Next-Image })

$OpenButton.Add_Click({ Choose-Image })
$FolderButton.Add_Click({ Choose-Folder })
$PrevButton.Add_Click({ Previous-Image })
$NextButton.Add_Click({ Next-Image })
$FitButton.Add_Click({ Fit-Image })
$ActualButton.Add_Click({ Set-Zoom 1.0; $Translate.X = 0; $Translate.Y = 0 })
$ZoomOutButton.Add_Click({ Set-Zoom ($script:Zoom / 1.15) })
$ZoomInButton.Add_Click({ Set-Zoom ($script:Zoom * 1.15) })
$RotateLeftButton.Add_Click({ $script:Rotation = ($script:Rotation - 90) % 360; Refresh-Transform })
$RotateRightButton.Add_Click({ $script:Rotation = ($script:Rotation + 90) % 360; Refresh-Transform })
$PlayButton.Add_Click({ Toggle-Slideshow })
$DeleteButton.Add_Click({ Delete-Current })
$CopyButton.Add_Click({
    if ($script:ImagePath) {
        [System.Windows.Clipboard]::SetText($script:ImagePath)
        $StatusText.Text = "Path copied"
    }
})
$FullButton.Add_Click({ $Window.WindowState = if ($Window.WindowState -eq "Maximized") { "Normal" } else { "Maximized" } })

$FileList.Add_SelectionChanged({
    if ($FileList.SelectedIndex -ge 0 -and $FileList.SelectedIndex -ne $script:CurrentIndex) {
        Show-Image $FileList.SelectedIndex
    }
})

$Viewer.Add_SizeChanged({
    if ($script:FitToWindow) { Fit-Image }
})

$Image.Add_MouseLeftButtonDown({
    param($sender, $event)
    $script:IsPanning = $true
    $script:PanStart = $event.GetPosition($Viewer)
    $Image.CaptureMouse() | Out-Null
})
$Image.Add_MouseMove({
    param($sender, $event)
    if ($script:IsPanning -and $script:PanStart) {
        $point = $event.GetPosition($Viewer)
        $Translate.X += $point.X - $script:PanStart.X
        $Translate.Y += $point.Y - $script:PanStart.Y
        $script:PanStart = $point
        $script:FitToWindow = $false
    }
})
$Image.Add_MouseLeftButtonUp({
    $script:IsPanning = $false
    $Image.ReleaseMouseCapture()
})
$Viewer.Add_PreviewMouseWheel({
    param($sender, $event)
    if ($event.Delta -gt 0) { Set-Zoom ($script:Zoom * 1.15) } else { Set-Zoom ($script:Zoom / 1.15) }
    $event.Handled = $true
})

$Window.Add_KeyDown({
    param($sender, $event)
    switch ($event.Key) {
        "O" {
            if ($event.KeyboardDevice.Modifiers -band [System.Windows.Input.ModifierKeys]::Control) {
                if ($event.KeyboardDevice.Modifiers -band [System.Windows.Input.ModifierKeys]::Shift) { Choose-Folder } else { Choose-Image }
            }
        }
        "Left" { Previous-Image }
        "Right" { Next-Image }
        "Home" { Show-Image 0 }
        "End" { Show-Image ($script:Files.Count - 1) }
        "Add" { Set-Zoom ($script:Zoom * 1.15) }
        "Subtract" { Set-Zoom ($script:Zoom / 1.15) }
        "OemPlus" { Set-Zoom ($script:Zoom * 1.15) }
        "OemMinus" { Set-Zoom ($script:Zoom / 1.15) }
        "D0" {
            if ($event.KeyboardDevice.Modifiers -band [System.Windows.Input.ModifierKeys]::Control) { Fit-Image }
        }
        "D1" {
            if ($event.KeyboardDevice.Modifiers -band [System.Windows.Input.ModifierKeys]::Control) { Set-Zoom 1.0; $Translate.X = 0; $Translate.Y = 0 }
        }
        "OemOpenBrackets" { $script:Rotation = ($script:Rotation - 90) % 360; Refresh-Transform }
        "OemCloseBrackets" { $script:Rotation = ($script:Rotation + 90) % 360; Refresh-Transform }
        "Space" { Toggle-Slideshow }
        "F11" { $Window.WindowState = if ($Window.WindowState -eq "Maximized") { "Normal" } else { "Maximized" } }
        "Delete" { Delete-Current }
        "Escape" { $Window.Close() }
    }
})

if ($args.Count -gt 0 -and (Test-Path -LiteralPath $args[0])) {
    Open-Path (Resolve-Path -LiteralPath $args[0]).Path
}

[void]$Window.ShowDialog()
