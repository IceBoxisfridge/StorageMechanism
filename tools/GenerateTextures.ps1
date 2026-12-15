# StorageMechanism S7 Texture Generator (4x supersampled DMS military-industrial vector art + _light.png overlays)
# Usage: powershell -ExecutionPolicy Bypass -File tools\GenerateTextures.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$root = Split-Path $PSScriptRoot -Parent
$bldDir = Join-Path $root 'Textures\StorageMechanism\Buildings'
$uiDir  = Join-Path $root 'Textures\StorageMechanism\UI'
New-Item -ItemType Directory -Force $bldDir | Out-Null
New-Item -ItemType Directory -Force $uiDir  | Out-Null

# DMS Military-Industrial Palette
$C_INK      = [System.Drawing.Color]::FromArgb(255, 22, 26, 30)
$C_INK_SOFT = [System.Drawing.Color]::FromArgb(220, 32, 37, 43)
$C_SHAD     = [System.Drawing.Color]::FromArgb(115, 10, 13, 16)
$C_DARKBAY  = [System.Drawing.Color]::FromArgb(255, 34, 39, 45)
$C_RECESSED = [System.Drawing.Color]::FromArgb(255, 48, 54, 61)
$C_STEEL_DK = [System.Drawing.Color]::FromArgb(255, 76, 84, 92)
$C_STEEL_MD = [System.Drawing.Color]::FromArgb(255, 102, 111, 120)
$C_STEEL_LT = [System.Drawing.Color]::FromArgb(255, 134, 144, 153)
$C_OLIVE_DK = [System.Drawing.Color]::FromArgb(255, 92, 98, 90)
$C_OLIVE_LT = [System.Drawing.Color]::FromArgb(255, 126, 133, 123)
$C_RIM_HI   = [System.Drawing.Color]::FromArgb(180, 198, 208, 216)
$C_AMBER    = [System.Drawing.Color]::FromArgb(255, 206, 150, 56)
$C_AMBER_DK = [System.Drawing.Color]::FromArgb(255, 128, 90, 32)
$C_LED_OFF  = [System.Drawing.Color]::FromArgb(255, 22, 34, 38)
$C_SCREEN_OFF = [System.Drawing.Color]::FromArgb(255, 20, 32, 36)
$C_CYAN_UI  = [System.Drawing.Color]::FromArgb(255, 72, 228, 210)
$C_CYAN_SOFT = [System.Drawing.Color]::FromArgb(140, 72, 228, 210)

function New-Canvas([int]$w, [int]$h) {
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    return @{ Bmp = $bmp; G = $g }
}

function Save-Downsampled([System.Drawing.Bitmap]$hi, [int]$outW, [int]$outH, [string]$path) {
    $out = New-Object System.Drawing.Bitmap($outW, $outH, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($out)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.DrawImage($hi, (New-Object System.Drawing.Rectangle(0, 0, $outW, $outH)), (New-Object System.Drawing.Rectangle(0, 0, $hi.Width, $hi.Height)), [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    $out.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $out.Dispose()
    $hi.Dispose()
}

function New-ChamferPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$c) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $pts = @(
        (New-Object System.Drawing.PointF(($x + $c), $y)),
        (New-Object System.Drawing.PointF(($x + $w - $c), $y)),
        (New-Object System.Drawing.PointF(($x + $w), ($y + $c))),
        (New-Object System.Drawing.PointF(($x + $w), ($y + $h - $c))),
        (New-Object System.Drawing.PointF(($x + $w - $c), ($y + $h))),
        (New-Object System.Drawing.PointF(($x + $c), ($y + $h))),
        (New-Object System.Drawing.PointF($x, ($y + $h - $c))),
        (New-Object System.Drawing.PointF($x, ($y + $c)))
    )
    $p.AddPolygon($pts)
    return $p
}

function Fill-ChamferGrad([System.Drawing.Graphics]$g, [float]$x, [float]$y, [float]$w, [float]$h, [float]$c, $colTop, $colBot, [float]$strokeW = 0, $strokeCol = $null) {
    $path = New-ChamferPath $x $y $w $h $c
    $rect = New-Object System.Drawing.RectangleF($x, $y, [Math]::Max(1, $w), [Math]::Max(1, $h))
    $br = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $colTop, $colBot, 90.0)
    $g.FillPath($br, $path)
    $br.Dispose()
    if ($strokeW -gt 0 -and $strokeCol -ne $null) {
        $pen = New-Object System.Drawing.Pen($strokeCol, $strokeW)
        $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $g.DrawPath($pen, $path)
        $pen.Dispose()
    }
    $path.Dispose()
}

function Draw-Rivet([System.Drawing.Graphics]$g, [float]$cx, [float]$cy, [float]$r) {
    $b1 = New-Object System.Drawing.SolidBrush($C_DARKBAY)
    $b2 = New-Object System.Drawing.SolidBrush($C_STEEL_LT)
    $g.FillEllipse($b1, $cx - $r, $cy - $r, $r * 2, $r * 2)
    $g.FillEllipse($b2, $cx - $r * 0.65, $cy - $r * 0.65, $r * 1.1, $r * 1.1)
    $b1.Dispose(); $b2.Dispose()
}

function Draw-HazardStrip([System.Drawing.Graphics]$g, [float]$x, [float]$y, [float]$w, [float]$h, [float]$stripe = 24) {
    $state = $g.Save()
    $g.SetClip((New-Object System.Drawing.RectangleF($x, $y, $w, $h)))
    $bBg = New-Object System.Drawing.SolidBrush($C_DARKBAY)
    $bAm = New-Object System.Drawing.SolidBrush($C_AMBER)
    $g.FillRectangle($bBg, $x, $y, $w, $h)
    for ($sx = -$h; $sx -lt ($w + $h); $sx += ($stripe * 2)) {
        $pts = @(
            (New-Object System.Drawing.PointF(($x + $sx), ($y + $h))),
            (New-Object System.Drawing.PointF(($x + $sx + $stripe), ($y + $h))),
            (New-Object System.Drawing.PointF(($x + $sx + $stripe + $h), $y)),
            (New-Object System.Drawing.PointF(($x + $sx + $h), $y))
        )
        $g.FillPolygon($bAm, $pts)
    }
    $bBg.Dispose(); $bAm.Dispose()
    $g.Restore($state)
    $pen = New-Object System.Drawing.Pen($C_INK_SOFT, 6)
    $g.DrawRectangle($pen, $x, $y, $w, $h)
    $pen.Dispose()
}

# Pure white-alpha glow primitives for _light.png (tinted dynamically at runtime by CompSMBreathingLight)
function Draw-GlowRect([System.Drawing.Graphics]$g, [float]$x, [float]$y, [float]$w, [float]$h, [float]$spread = 28) {
    $layers = @(
        @{ pad = $spread;        a = 30 },
        @{ pad = $spread * 0.65; a = 60 },
        @{ pad = $spread * 0.35; a = 115 },
        @{ pad = $spread * 0.12; a = 195 },
        @{ pad = 0;              a = 255 }
    )
    foreach ($L in $layers) {
        $p = [float]$L.pad
        $br = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb($L.a, 255, 255, 255))
        $g.FillRectangle($br, $x - $p, $y - $p, $w + $p * 2, $h + $p * 2)
        $br.Dispose()
    }
}

function Draw-GlowRing([System.Drawing.Graphics]$g, [float]$cx, [float]$cy, [float]$r, [float]$thick, [float]$spread = 36) {
    $layers = @(
        @{ w = $thick + $spread * 2.0; a = 26 },
        @{ w = $thick + $spread * 1.2; a = 58 },
        @{ w = $thick + $spread * 0.6; a = 120 },
        @{ w = $thick + $spread * 0.2; a = 200 },
        @{ w = $thick;                 a = 255 }
    )
    foreach ($L in $layers) {
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb($L.a, 255, 255, 255), [float]$L.w)
        $g.DrawEllipse($pen, $cx - $r, $cy - $r, $r * 2, $r * 2)
        $pen.Dispose()
    }
}

function Draw-GlowPoly([System.Drawing.Graphics]$g, [System.Drawing.PointF[]]$pts, [float]$spread = 24) {
    $layers = @(
        @{ w = $spread * 2.0; a = 28 },
        @{ w = $spread * 1.2; a = 68 },
        @{ w = $spread * 0.5; a = 140 }
    )
    foreach ($L in $layers) {
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb($L.a, 255, 255, 255), [float]$L.w)
        $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $g.DrawPolygon($pen, $pts)
        $pen.Dispose()
    }
    $br = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
    $g.FillPolygon($br, $pts)
    $br.Dispose()
}

# =========================================================================
# 1. SM_ProtoCore (2x2 -> 512x512, 4x = 2048x2048)
# =========================================================================
function Build-ProtoCore {
    $S = 2048
    $base = New-Canvas $S $S
    $lite = New-Canvas $S $S
    $g = $base.G; $gl = $lite.G

    # Ground shadow
    $bSh = New-Object System.Drawing.SolidBrush($C_SHAD)
    $pSh = New-ChamferPath 135 160 1790 1790 130
    $g.FillPath($bSh, $pSh); $pSh.Dispose(); $bSh.Dispose()

    # Outer heavy armored hull
    Fill-ChamferGrad $g 120 120 1808 1808 130 $C_STEEL_LT $C_STEEL_DK 28 $C_INK

    # Top/left rim bevel highlight
    $pHi = New-Object System.Drawing.Pen($C_RIM_HI, 10)
    $g.DrawLine($pHi, 260, 140, 1788, 140)
    $g.DrawLine($pHi, 140, 260, 140, 1788)
    $pHi.Dispose()

    # DMS olive-slate military upper armor plate
    Fill-ChamferGrad $g 220 220 1608 1608 90 $C_OLIVE_LT $C_OLIVE_DK 18 $C_INK_SOFT

    # 4 corner heavy clamp brackets + rivets
    $corners = @(
        @(175, 175), @(1695, 175), @(175, 1695), @(1695, 1695)
    )
    foreach ($co in $corners) {
        Fill-ChamferGrad $g $co[0] $co[1] 178 178 24 $C_STEEL_MD $C_DARKBAY 14 $C_INK
        Draw-Rivet $g ($co[0] + 45) ($co[1] + 45) 14
        Draw-Rivet $g ($co[0] + 133) ($co[1] + 133) 14
    }

    # Top & bottom recessed cooling louvers
    Fill-ChamferGrad $g 560 250 928 160 18 $C_DARKBAY $C_RECESSED 12 $C_INK_SOFT
    $pSlot = New-Object System.Drawing.Pen($C_INK, 14)
    for ($sx = 610; $sx -le 1438; $sx += 58) {
        $g.DrawLine($pSlot, $sx, 272, $sx, 388)
    }
    $pSlot.Dispose()

    # Lower hazard caution strip + data conduit port
    Draw-HazardStrip $g 580 1640 888 96 42
    Fill-ChamferGrad $g 860 1755 328 115 16 $C_STEEL_MD $C_DARKBAY 14 $C_INK
    $bPort = New-Object System.Drawing.SolidBrush($C_DARKBAY)
    for ($px = 900; $px -le 1110; $px += 70) {
        $g.FillRectangle($bPort, $px, 1788, 42, 52)
    }
    $bPort.Dispose()

    # Left & right recessed cassette bus channels
    Fill-ChamferGrad $g 255 560 155 928 20 $C_DARKBAY $C_RECESSED 12 $C_INK_SOFT
    Fill-ChamferGrad $g 1638 560 155 928 20 $C_DARKBAY $C_RECESSED 12 $C_INK_SOFT
    $pRib = New-Object System.Drawing.Pen($C_STEEL_DK, 16)
    for ($sy = 610; $sy -le 1438; $sy += 74) {
        $g.DrawLine($pRib, 275, $sy, 390, $sy)
        $g.DrawLine($pRib, 1658, $sy, 1773, $sy)
    }
    $pRib.Dispose()

    # Central octagonal magnetic-sorting core well
    Fill-ChamferGrad $g 484 484 1080 1080 220 $C_DARKBAY $C_RECESSED 22 $C_INK
    Fill-ChamferGrad $g 564 564 920 920 180 $C_STEEL_MD $C_STEEL_DK 16 $C_INK_SOFT

    # Inner dark optical drum
    $bWell = New-Object System.Drawing.SolidBrush($C_DARKBAY)
    $g.FillEllipse($bWell, 644, 644, 760, 760)
    $bWell.Dispose()
    $pWell = New-Object System.Drawing.Pen($C_INK, 20)
    $g.DrawEllipse($pWell, 644, 644, 760, 760)
    $pWell.Dispose()

    # Recessed LED ring (off state on base) + 4 armored shroud spokes
    $pLedOff = New-Object System.Drawing.Pen($C_LED_OFF, 56)
    $g.DrawEllipse($pLedOff, 724, 724, 600, 600)
    $pLedOff.Dispose()

    # Center armored hub cap
    Fill-ChamferGrad $g 864 864 320 320 64 $C_OLIVE_LT $C_STEEL_DK 18 $C_INK
    Draw-Rivet $g 930 930 16; Draw-Rivet $g 1118 930 16
    Draw-Rivet $g 930 1118 16; Draw-Rivet $g 1118 1118 16
    $bCoreDot = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    $g.FillEllipse($bCoreDot, 974, 974, 100, 100)
    $bCoreDot.Dispose()

    # 4 armored bridge ribs across the core ring
    $ribs = @(
        @(984, 614, 80, 230), @(984, 1204, 80, 230),
        @(614, 984, 230, 80), @(1204, 984, 230, 80)
    )
    foreach ($rb in $ribs) {
        Fill-ChamferGrad $g $rb[0] $rb[1] $rb[2] $rb[3] 12 $C_STEEL_LT $C_STEEL_DK 12 $C_INK
    }

    # 4 corner LED bar housings (off on base)
    $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    $ledBars = @(
        @(420, 420, 120, 32), @(1508, 420, 120, 32),
        @(420, 1596, 120, 32), @(1508, 1596, 120, 32)
    )
    foreach ($lb in $ledBars) {
        $g.FillRectangle($bLed, $lb[0], $lb[1], $lb[2], $lb[3])
    }
    $bLed.Dispose()

    # === Breathing Light Overlay ===
    Draw-GlowRing $gl 1024 1024 300 44 52
    # Center pulse core
    $bCenterGlow = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(65, 255, 255, 255))
    $gl.FillEllipse($bCenterGlow, 938, 938, 172, 172)
    $bCenterGlow.Dispose()
    $bCenterCore = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
    $gl.FillEllipse($bCenterCore, 982, 982, 84, 84)
    $bCenterCore.Dispose()
    foreach ($lb in $ledBars) {
        Draw-GlowRect $gl $lb[0] $lb[1] $lb[2] $lb[3] 30
    }

    # UI Icon copy (before dispose, bake subtle cyan glow onto UI icon so menu preview pops!)
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.28; $cm.Matrix11 = 0.92; $cm.Matrix22 = 0.84; $cm.Matrix33 = 0.92
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose()

    $g.Dispose(); $gl.Dispose(); $ui.G.Dispose()
    Save-Downsampled $base.Bmp 512 512 (Join-Path $bldDir 'SM_ProtoCore.png')
    Save-Downsampled $lite.Bmp 512 512 (Join-Path $bldDir 'SM_ProtoCore_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_ProtoCore.png')
}

# =========================================================================
# 2. SM_FieldRack (1x2 -> N/S 288x544, E/W 544x288; 4x supersampled)
# =========================================================================
function Build-FieldRackVariant([string]$dir) {
    $horiz = ($dir -eq 'east' -or $dir -eq 'west')
    $outW = if ($horiz) { 544 } else { 288 }
    $outH = if ($horiz) { 288 } else { 544 }
    $W = $outW * 4; $H = $outH * 4
    $base = New-Canvas $W $H
    $lite = New-Canvas $W $H
    $g = $base.G; $gl = $lite.G

    $m = 76
    # Shadow
    $bSh = New-Object System.Drawing.SolidBrush($C_SHAD)
    $pSh = New-ChamferPath ($m + 18) ($m + 28) ($W - $m * 2) ($H - $m * 2) 64
    $g.FillPath($bSh, $pSh); $pSh.Dispose(); $bSh.Dispose()

    # Outer steel frame
    Fill-ChamferGrad $g $m $m ($W - $m * 2) ($H - $m * 2) 64 $C_STEEL_LT $C_STEEL_DK 26 $C_INK
    # Inner olive military armor chassis
    Fill-ChamferGrad $g ($m + 54) ($m + 54) ($W - ($m + 54) * 2) ($H - ($m + 54) * 2) 40 $C_OLIVE_LT $C_OLIVE_DK 16 $C_INK_SOFT

    # Corner rivets
    Draw-Rivet $g ($m + 96) ($m + 96) 14
    Draw-Rivet $g ($W - $m - 96) ($m + 96) 14
    Draw-Rivet $g ($m + 96) ($H - $m - 96) 14
    Draw-Rivet $g ($W - $m - 96) ($H - $m - 96) 14

    if (-not $horiz) {
        # Vertical 1x2 magnetic tape cassette bays (4 stacked rugged cartridge drawers)
        $bayX = $m + 110; $bayW = $W - ($m + 110) * 2
        $startY = $m + 170; $bayH = 365; $gap = 46
        for ($i = 0; $i -lt 4; $i++) {
            $by = $startY + $i * ($bayH + $gap)
            Fill-ChamferGrad $g $bayX $by $bayW $bayH 20 $C_DARKBAY $C_RECESSED 14 $C_INK
            # Cassette cartridge handle + grip ribs
            Fill-ChamferGrad $g ($bayX + 36) ($by + 42) ($bayW - 155) ($bayH - 84) 12 $C_STEEL_MD $C_STEEL_DK 10 $C_INK_SOFT
            $pGrip = New-Object System.Drawing.Pen($C_DARKBAY, 12)
            for ($gy = $by + 95; $gy -le $by + $bayH - 95; $gy += 48) {
                $g.DrawLine($pGrip, $bayX + 76, $gy, $bayX + $bayW - 165, $gy)
            }
            $pGrip.Dispose()
            # Status LED strip on right side of each bay
            $lx = $bayX + $bayW - 88; $ly = $by + 74; $lw = 44; $lh = $bayH - 148
            $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
            $g.FillRectangle($bLed, $lx, $ly, $lw, $lh); $bLed.Dispose()
            Draw-GlowRect $gl $lx $ly $lw $lh 26
        }
        # Accent stripe at front end depending on North/South
        $hy = if ($dir -eq 'south') { $H - $m - 122 } else { $m + 78 }
        Draw-HazardStrip $g ($m + 160) $hy ($W - ($m + 160) * 2) 52 28
    } else {
        # Horizontal 2x1 magnetic tape cassette bays (4 side-by-side bays)
        $bayY = $m + 110; $bayH = $H - ($m + 110) * 2
        $startX = $m + 170; $bayW = 365; $gap = 46
        for ($i = 0; $i -lt 4; $i++) {
            $bx = $startX + $i * ($bayW + $gap)
            Fill-ChamferGrad $g $bx $bayY $bayW $bayH 20 $C_DARKBAY $C_RECESSED 14 $C_INK
            Fill-ChamferGrad $g ($bx + 42) ($bayY + 36) ($bayW - 84) ($bayH - 155) 12 $C_STEEL_MD $C_STEEL_DK 10 $C_INK_SOFT
            $pGrip = New-Object System.Drawing.Pen($C_DARKBAY, 12)
            for ($gx = $bx + 95; $gx -le $bx + $bayW - 95; $gx += 48) {
                $g.DrawLine($pGrip, $gx, $bayY + 76, $gx, $bayY + $bayH - 165)
            }
            $pGrip.Dispose()
            $lx = $bx + 74; $ly = $bayY + $bayH - 88; $lw = $bayW - 148; $lh = 44
            $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
            $g.FillRectangle($bLed, $lx, $ly, $lw, $lh); $bLed.Dispose()
            Draw-GlowRect $gl $lx $ly $lw $lh 26
        }
        $hx = if ($dir -eq 'east') { $W - $m - 122 } else { $m + 78 }
        Draw-HazardStrip $g $hx ($m + 160) 52 ($H - ($m + 160) * 2) 28
    }

    if ($dir -eq 'south') {
        # Render centered square UI icon from south variant
        $uiS = 1024
        $ui = New-Canvas $uiS $uiS
        $scale = 0.44
        $dw = [int]($W * $scale); $dh = [int]($H * $scale)
        $ox = [int](($uiS - $dw) / 2); $oy = [int](($uiS - $dh) / 2)
        $ui.G.DrawImage($base.Bmp, $ox, $oy, $dw, $dh)
        $cm = New-Object System.Drawing.Imaging.ColorMatrix
        $cm.Matrix00 = 0.28; $cm.Matrix11 = 0.92; $cm.Matrix22 = 0.84; $cm.Matrix33 = 0.95
        $ia = New-Object System.Drawing.Imaging.ImageAttributes
        $ia.SetColorMatrix($cm)
        $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle($ox, $oy, $dw, $dh)), 0, 0, $W, $H, [System.Drawing.GraphicsUnit]::Pixel, $ia)
        $ia.Dispose(); $ui.G.Dispose()
        Save-Downsampled $ui.Bmp 128 128 (Join-Path $uiDir 'SM_FieldRack.png')
    }

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp $outW $outH (Join-Path $bldDir ("SM_FieldRack_{0}.png" -f $dir))
    Save-Downsampled $lite.Bmp $outW $outH (Join-Path $bldDir ("SM_FieldRack_{0}_light.png" -f $dir))
}

# =========================================================================
# 3. SM_Hopper (1x1 -> 288x288, 4x = 1152x1152)
# =========================================================================
function Build-Hopper {
    $S = 1152
    $base = New-Canvas $S $S
    $lite = New-Canvas $S $S
    $g = $base.G; $gl = $lite.G

    # Shadow
    $bSh = New-Object System.Drawing.SolidBrush($C_SHAD)
    $pSh = New-ChamferPath 96 112 976 976 92
    $g.FillPath($bSh, $pSh); $pSh.Dispose(); $bSh.Dispose()

    # Outer heavy intake housing
    Fill-ChamferGrad $g 84 84 984 984 92 $C_STEEL_LT $C_STEEL_DK 24 $C_INK

    # 4 corner amber caution pads
    $pads = @(@(116,116), @(900,116), @(116,900), @(900,900))
    foreach ($pd in $pads) {
        Fill-ChamferGrad $g $pd[0] $pd[1] 136 136 22 $C_AMBER $C_AMBER_DK 12 $C_INK
        Draw-Rivet $g ($pd[0] + 68) ($pd[1] + 68) 14
    }

    # Sloped funnel bevel walls
    Fill-ChamferGrad $g 196 196 760 760 64 $C_OLIVE_LT $C_DARKBAY 18 $C_INK
    # Funnel diagonal crease lines
    $pCrease = New-Object System.Drawing.Pen($C_INK_SOFT, 14)
    $g.DrawLine($pCrease, 210, 210, 355, 355)
    $g.DrawLine($pCrease, 942, 210, 797, 355)
    $g.DrawLine($pCrease, 210, 942, 355, 797)
    $g.DrawLine($pCrease, 942, 942, 797, 797)
    $pCrease.Dispose()

    # Deep magnetic intake throat
    Fill-ChamferGrad $g 346 346 460 460 44 $C_DARKBAY $C_INK 18 $C_INK
    # Inner magnetic aperture rim (off on base)
    $pRimOff = New-Object System.Drawing.Pen($C_LED_OFF, 26)
    $g.DrawRectangle($pRimOff, 396, 396, 360, 360)
    $pRimOff.Dispose()

    # 4 inward intake chevron indicators
    $chevrons = @(
        @( (New-Object System.Drawing.PointF(506, 224)), (New-Object System.Drawing.PointF(646, 224)), (New-Object System.Drawing.PointF(576, 304)) ),
        @( (New-Object System.Drawing.PointF(506, 928)), (New-Object System.Drawing.PointF(646, 928)), (New-Object System.Drawing.PointF(576, 848)) ),
        @( (New-Object System.Drawing.PointF(224, 506)), (New-Object System.Drawing.PointF(224, 646)), (New-Object System.Drawing.PointF(304, 576)) ),
        @( (New-Object System.Drawing.PointF(928, 506)), (New-Object System.Drawing.PointF(928, 646)), (New-Object System.Drawing.PointF(848, 576)) )
    )
    $bCh = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    foreach ($ch in $chevrons) {
        $g.FillPolygon($bCh, $ch)
        Draw-GlowPoly $gl $ch 22
    }
    $bCh.Dispose()

    # Subtle glowing throat perimeter
    Draw-GlowRect $gl 398 398 356 20 18
    Draw-GlowRect $gl 398 734 356 20 18
    Draw-GlowRect $gl 398 398 20 356 18
    Draw-GlowRect $gl 734 398 20 356 18

    # UI Icon
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.28; $cm.Matrix11 = 0.92; $cm.Matrix22 = 0.84; $cm.Matrix33 = 0.92
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 288 288 (Join-Path $bldDir 'SM_Hopper.png')
    Save-Downsampled $lite.Bmp 288 288 (Join-Path $bldDir 'SM_Hopper_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_Hopper.png')
}

# =========================================================================
# 4. SM_Terminal (1x1 standing kiosk -> 288x288, 4x = 1152x1152)
# =========================================================================
function Build-TerminalVariant([string]$dir) {
    $S = 1152
    $base = New-Canvas $S $S
    $lite = New-Canvas $S $S
    $g = $base.G; $gl = $lite.G

    # Base pedestal shadow
    $bSh = New-Object System.Drawing.SolidBrush($C_SHAD)
    $pSh = New-ChamferPath 200 220 770 770 68
    $g.FillPath($bSh, $pSh); $pSh.Dispose(); $bSh.Dispose()

    # Heavy steel pedestal deck
    Fill-ChamferGrad $g 184 184 784 784 68 $C_STEEL_MD $C_STEEL_DK 24 $C_INK
    Draw-Rivet $g 248 248 14; Draw-Rivet $g 904 248 14
    Draw-Rivet $g 248 904 14; Draw-Rivet $g 904 904 14

    if ($dir -eq 'south') {
        # Facing South (front view: tall hooded tactical console facing player)
        Fill-ChamferGrad $g 252 170 648 690 52 $C_OLIVE_LT $C_OLIVE_DK 20 $C_INK
        # Recessed screen hood
        Fill-ChamferGrad $g 316 244 520 330 24 $C_DARKBAY $C_SCREEN_OFF 16 $C_INK
        # Keypad deck below screen
        Fill-ChamferGrad $g 320 620 512 184 18 $C_STEEL_LT $C_STEEL_DK 14 $C_INK_SOFT
        Draw-HazardStrip $g 346 824 460 44 22
        # Glowing tactical screen + status LEDs
        Draw-GlowRect $gl 352 280 448 258 26
        Draw-GlowRect $gl 356 664 110 26 14
        Draw-GlowRect $gl 728 664 68 26 14
    } elseif ($dir -eq 'north') {
        # Back view: armored rear cooling casing + conduit bus + top beacon bar
        Fill-ChamferGrad $g 252 190 648 670 52 $C_STEEL_LT $C_STEEL_DK 20 $C_INK
        Fill-ChamferGrad $g 320 270 512 460 24 $C_DARKBAY $C_RECESSED 16 $C_INK_SOFT
        $pSl = New-Object System.Drawing.Pen($C_INK, 14)
        for ($sy = 320; $sy -le 680; $sy += 56) { $g.DrawLine($pSl, 360, $sy, 792, $sy) }
        $pSl.Dispose()
        Draw-HazardStrip $g 346 766 460 44 22
        # Top status beacon strip visible from rear
        $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
        $g.FillRectangle($bLed, 430, 210, 292, 32); $bLed.Dispose()
        Draw-GlowRect $gl 430 210 292 32 22
    } elseif ($dir -eq 'east') {
        # Side profile facing East (screen angled toward right)
        Fill-ChamferGrad $g 240 210 560 710 48 $C_OLIVE_LT $C_OLIVE_DK 20 $C_INK
        Fill-ChamferGrad $g 710 268 188 570 28 $C_STEEL_MD $C_DARKBAY 18 $C_INK
        Fill-ChamferGrad $g 740 310 132 310 14 $C_DARKBAY $C_SCREEN_OFF 12 $C_INK
        Draw-HazardStrip $g 300 830 440 44 22
        Draw-GlowRect $gl 764 334 86 262 24
        Draw-GlowRect $gl 410 300 90 28 16
    } else {
        # Side profile facing West (screen angled toward left)
        Fill-ChamferGrad $g 352 210 560 710 48 $C_OLIVE_LT $C_OLIVE_DK 20 $C_INK
        Fill-ChamferGrad $g 254 268 188 570 28 $C_STEEL_MD $C_DARKBAY 18 $C_INK
        Fill-ChamferGrad $g 280 310 132 310 14 $C_DARKBAY $C_SCREEN_OFF 12 $C_INK
        Draw-HazardStrip $g 412 830 440 44 22
        Draw-GlowRect $gl 302 334 86 262 24
        Draw-GlowRect $gl 652 300 90 28 16
    }

    if ($dir -eq 'south') {
        $ui = New-Canvas $S $S
        $ui.G.DrawImage($base.Bmp, 0, 0)
        $cm = New-Object System.Drawing.Imaging.ColorMatrix
        $cm.Matrix00 = 0.28; $cm.Matrix11 = 0.92; $cm.Matrix22 = 0.84; $cm.Matrix33 = 0.95
        $ia = New-Object System.Drawing.Imaging.ImageAttributes
        $ia.SetColorMatrix($cm)
        $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
        $ia.Dispose(); $ui.G.Dispose()
        Save-Downsampled $ui.Bmp 128 128 (Join-Path $uiDir 'SM_Terminal.png')
    }

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 288 288 (Join-Path $bldDir ("SM_Terminal_{0}.png" -f $dir))
    Save-Downsampled $lite.Bmp 288 288 (Join-Path $bldDir ("SM_Terminal_{0}_light.png" -f $dir))
}

# =========================================================================
# 5. SM_WallTerminal (1x1 wall-mounted panel -> 256x256, 4x = 1024x1024)
#    Aligned flush to the wall edge behind Rotation.FacingCell
# =========================================================================
function Build-WallTerminalVariant([string]$dir) {
    $S = 1024
    $base = New-Canvas $S $S
    $lite = New-Canvas $S $S
    $g = $base.G; $gl = $lite.G

    if ($dir -eq 'south') {
        # Wall is to North (top of tile) -> panel bolted flush along top edge facing South
        Fill-ChamferGrad $g 192 20 640 310 34 $C_STEEL_LT $C_OLIVE_DK 22 $C_INK
        Fill-ChamferGrad $g 254 68 380 184 18 $C_DARKBAY $C_SCREEN_OFF 14 $C_INK
        Fill-ChamferGrad $g 672 72 110 176 14 $C_STEEL_MD $C_DARKBAY 12 $C_INK_SOFT
        Draw-HazardStrip $g 248 272 528 32 18
        Draw-GlowRect $gl 282 96 324 128 24
        Draw-GlowRect $gl 700 104 54 44 16
    } elseif ($dir -eq 'north') {
        # Wall is to South (bottom of tile) -> panel bolted flush along bottom edge facing North
        Fill-ChamferGrad $g 192 694 640 310 34 $C_STEEL_LT $C_STEEL_DK 22 $C_INK
        Fill-ChamferGrad $g 254 762 516 180 18 $C_DARKBAY $C_RECESSED 14 $C_INK_SOFT
        $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
        $g.FillRectangle($bLed, 320, 720, 384, 28); $bLed.Dispose()
        Draw-GlowRect $gl 320 720 384 28 22
    } elseif ($dir -eq 'east') {
        # Wall is to West (left of tile) -> panel bolted flush along left edge facing East
        Fill-ChamferGrad $g 20 192 310 640 34 $C_STEEL_LT $C_OLIVE_DK 22 $C_INK
        Fill-ChamferGrad $g 78 254 184 380 18 $C_DARKBAY $C_SCREEN_OFF 14 $C_INK
        Fill-ChamferGrad $g 82 672 176 110 14 $C_STEEL_MD $C_DARKBAY 12 $C_INK_SOFT
        Draw-GlowRect $gl 106 282 128 324 24
        Draw-GlowRect $gl 114 700 110 42 16
    } else {
        # Wall is to East (right of tile) -> panel bolted flush along right edge facing West
        Fill-ChamferGrad $g 694 192 310 640 34 $C_STEEL_LT $C_OLIVE_DK 22 $C_INK
        Fill-ChamferGrad $g 762 254 184 380 18 $C_DARKBAY $C_SCREEN_OFF 14 $C_INK
        Fill-ChamferGrad $g 766 672 176 110 14 $C_STEEL_MD $C_DARKBAY 12 $C_INK_SOFT
        Draw-GlowRect $gl 790 282 128 324 24
        Draw-GlowRect $gl 800 700 110 42 16
    }

    if ($dir -eq 'south') {
        # Centered wall-panel icon for architect menu
        $ui = New-Canvas $S $S
        Fill-ChamferGrad $ui.G 112 248 800 528 48 $C_STEEL_LT $C_OLIVE_DK 24 $C_INK
        Fill-ChamferGrad $ui.G 180 320 460 288 22 $C_DARKBAY $C_SCREEN_OFF 16 $C_INK
        Fill-ChamferGrad $ui.G 680 328 160 272 18 $C_STEEL_MD $C_DARKBAY 14 $C_INK_SOFT
        Draw-HazardStrip $ui.G 180 656 664 56 26
        $bGlow = New-Object System.Drawing.SolidBrush($C_CYAN_UI)
        $ui.G.FillRectangle($bGlow, 212, 356, 396, 216)
        $ui.G.FillRectangle($bGlow, 716, 368, 88, 64)
        $bGlow.Dispose(); $ui.G.Dispose()
        Save-Downsampled $ui.Bmp 128 128 (Join-Path $uiDir 'SM_WallTerminal.png')
    }

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 256 256 (Join-Path $bldDir ("SM_WallTerminal_{0}.png" -f $dir))
    Save-Downsampled $lite.Bmp 256 256 (Join-Path $bldDir ("SM_WallTerminal_{0}_light.png" -f $dir))
}

# =========================================================================
# 6. UI Action Icons (128x128, 4x = 512x512): VaultInventory + MigrateVoidVault
# =========================================================================
function Build-UIIcons {
    $S = 512
    # VaultInventory: DMS armored matrix crate with luminous cyan storage grid
    $c1 = New-Canvas $S $S; $g = $c1.G
    Fill-ChamferGrad $g 44 44 424 424 46 $C_STEEL_LT $C_STEEL_DK 16 $C_INK
    Fill-ChamferGrad $g 86 86 340 340 28 $C_DARKBAY $C_RECESSED 12 $C_INK_SOFT
    $bCell = New-Object System.Drawing.SolidBrush($C_CYAN_UI)
    $bDim  = New-Object System.Drawing.SolidBrush($C_CYAN_SOFT)
    for ($r = 0; $r -lt 3; $r++) {
        for ($col = 0; $col -lt 3; $col++) {
            $cx = 118 + $col * 98; $cy = 118 + $r * 98
            $br = if (($r + $col) % 2 -eq 0) { $bCell } else { $bDim }
            $g.FillRectangle($br, $cx, $cy, 76, 76)
        }
    }
    $bCell.Dispose(); $bDim.Dispose(); $g.Dispose()
    Save-Downsampled $c1.Bmp 128 128 (Join-Path $uiDir 'VaultInventory.png')

    # MigrateVoidVault: Dual armored vault boxes with bold cyan transfer arrow
    $c2 = New-Canvas $S $S; $g = $c2.G
    Fill-ChamferGrad $g 34 116 176 280 24 $C_STEEL_MD $C_DARKBAY 14 $C_INK
    Fill-ChamferGrad $g 302 116 176 280 24 $C_OLIVE_LT $C_OLIVE_DK 14 $C_INK
    $bArr = New-Object System.Drawing.SolidBrush($C_CYAN_UI)
    $pArr = New-Object System.Drawing.Pen($C_INK, 12)
    $pts = @(
        (New-Object System.Drawing.PointF(160, 224)),
        (New-Object System.Drawing.PointF(286, 224)),
        (New-Object System.Drawing.PointF(286, 174)),
        (New-Object System.Drawing.PointF(392, 256)),
        (New-Object System.Drawing.PointF(286, 338)),
        (New-Object System.Drawing.PointF(286, 288)),
        (New-Object System.Drawing.PointF(160, 288))
    )
    $g.FillPolygon($bArr, $pts)
    $g.DrawPolygon($pArr, $pts)
    $bArr.Dispose(); $pArr.Dispose(); $g.Dispose()
    Save-Downsampled $c2.Bmp 128 128 (Join-Path $uiDir 'MigrateVoidVault.png')
}

Write-Host 'Generating DMS 4x supersampled vector textures...'
Build-ProtoCore
foreach ($d in 'north', 'south', 'east', 'west') { Build-FieldRackVariant $d }
Build-Hopper
foreach ($d in 'north', 'south', 'east', 'west') { Build-TerminalVariant $d }
foreach ($d in 'north', 'south', 'east', 'west') { Build-WallTerminalVariant $d }
Build-UIIcons

$count = @(Get-ChildItem (Join-Path $root 'Textures\StorageMechanism') -Recurse -Filter 'SM_*.png').Count + 2
Write-Host "TEXTURES OK: generated DMS textures + _light.png overlays (new files: $count)"
