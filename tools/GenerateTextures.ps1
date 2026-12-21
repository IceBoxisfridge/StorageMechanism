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
$C_PLASTEEL_LT = [System.Drawing.Color]::FromArgb(255, 168, 180, 192)
$C_PLASTEEL_MD = [System.Drawing.Color]::FromArgb(255, 122, 134, 146)
$C_TITAN_DK    = [System.Drawing.Color]::FromArgb(255, 52, 60, 70)
$C_GOLD_LT     = [System.Drawing.Color]::FromArgb(255, 222, 182, 86)
$C_GOLD_DK     = [System.Drawing.Color]::FromArgb(255, 142, 108, 40)
$C_ABYSS       = [System.Drawing.Color]::FromArgb(255, 10, 14, 22)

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

# =========================================================================
# 7. SM_ArrayCore (Stage II, 2x2 -> 512x512, 4x = 2048x2048)
# =========================================================================
function Build-ArrayCore {
    $S = 2048
    $base = New-Canvas $S $S
    $lite = New-Canvas $S $S
    $g = $base.G; $gl = $lite.G

    # Ground shadow
    $bSh = New-Object System.Drawing.SolidBrush($C_SHAD)
    $pSh = New-ChamferPath 115 140 1830 1830 150
    $g.FillPath($bSh, $pSh); $pSh.Dispose(); $bSh.Dispose()

    # Outer heavy reinforced gunmetal hull
    Fill-ChamferGrad $g 100 100 1848 1848 150 $C_PLASTEEL_LT $C_TITAN_DK 28 $C_INK

    # Top/left bevel highlight
    $pHi = New-Object System.Drawing.Pen($C_RIM_HI, 10)
    $g.DrawLine($pHi, 260, 120, 1788, 120)
    $g.DrawLine($pHi, 120, 260, 120, 1788)
    $pHi.Dispose()

    # Recessed dark titanium chassis deck
    Fill-ChamferGrad $g 200 200 1648 1648 110 $C_STEEL_DK $C_DARKBAY 18 $C_INK_SOFT

    # 4 heavy armored corner stabilizer modules
    $mods = @(
        @(160, 160), @(1580, 160), @(160, 1580), @(1580, 1580)
    )
    foreach ($mo in $mods) {
        Fill-ChamferGrad $g $mo[0] $mo[1] 308 308 36 $C_OLIVE_LT $C_OLIVE_DK 16 $C_INK
        Fill-ChamferGrad $g ($mo[0] + 42) ($mo[1] + 42) 224 224 22 $C_STEEL_MD $C_DARKBAY 12 $C_INK_SOFT
        Draw-Rivet $g ($mo[0] + 74) ($mo[1] + 74) 14
        Draw-Rivet $g ($mo[0] + 234) ($mo[1] + 74) 14
        Draw-Rivet $g ($mo[0] + 74) ($mo[1] + 234) 14
        Draw-Rivet $g ($mo[0] + 234) ($mo[1] + 234) 14
    }

    # 4 cardinal bus heatsink manifolds
    Fill-ChamferGrad $g 560 190 928 175 24 $C_STEEL_MD $C_DARKBAY 14 $C_INK
    Fill-ChamferGrad $g 560 1683 928 175 24 $C_STEEL_MD $C_DARKBAY 14 $C_INK
    Fill-ChamferGrad $g 190 560 175 928 24 $C_STEEL_MD $C_DARKBAY 14 $C_INK
    Fill-ChamferGrad $g 1683 560 175 928 24 $C_STEEL_MD $C_DARKBAY 14 $C_INK

    # Heatsink fins on top/left/right; hazard strip on south front
    $pFin = New-Object System.Drawing.Pen($C_INK, 14)
    for ($fx = 616; $fx -le 1432; $fx += 58) {
        $g.DrawLine($pFin, $fx, 212, $fx, 336)
    }
    for ($fy = 616; $fy -le 1432; $fy += 58) {
        $g.DrawLine($pFin, 212, $fy, 336, $fy)
        $g.DrawLine($pFin, 1712, $fy, 1836, $fy)
    }
    $pFin.Dispose()
    Draw-HazardStrip $g 620 1720 808 92 40

    # Central dual-stage octagonal folding array bay
    Fill-ChamferGrad $g 420 420 1208 1208 250 $C_DARKBAY $C_ABYSS 24 $C_INK
    Fill-ChamferGrad $g 504 504 1040 1040 210 $C_PLASTEEL_MD $C_TITAN_DK 18 $C_INK
    Fill-ChamferGrad $g 596 596 856 856 170 $C_DARKBAY $C_ABYSS 16 $C_INK

    # Recessed outer emitter ring (off state)
    $pOff = New-Object System.Drawing.Pen($C_LED_OFF, 44)
    $g.DrawEllipse($pOff, 654, 654, 740, 740)
    $pOff.Dispose()

    # 2x2 folded array core cells inside center
    $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    $cells = @(
        @(780, 780, 210, 210), @(1058, 780, 210, 210),
        @(780, 1058, 210, 210), @(1058, 1058, 210, 210)
    )
    foreach ($ce in $cells) {
        Fill-ChamferGrad $g $ce[0] $ce[1] $ce[2] $ce[3] 26 $C_STEEL_MD $C_DARKBAY 14 $C_INK
        $g.FillRectangle($bLed, ($ce[0] + 44), ($ce[1] + 44), 122, 122)
    }

    # Cross armor bridges & central lock node
    Fill-ChamferGrad $g 988 530 72 988 12 $C_PLASTEEL_LT $C_STEEL_DK 12 $C_INK
    Fill-ChamferGrad $g 530 988 988 72 12 $C_PLASTEEL_LT $C_STEEL_DK 12 $C_INK
    Fill-ChamferGrad $g 944 944 160 160 32 $C_PLASTEEL_LT $C_TITAN_DK 14 $C_INK
    $g.FillEllipse($bLed, 984, 984, 80, 80)

    # 4 side bus LED bars
    $bars = @(
        @(760, 382, 528, 28), @(760, 1638, 528, 28),
        @(382, 760, 28, 528), @(1638, 760, 28, 528)
    )
    foreach ($br in $bars) {
        $g.FillRectangle($bLed, $br[0], $br[1], $br[2], $br[3])
    }
    $bLed.Dispose()

    # === Breathing Light Overlay ===
    Draw-GlowRing $gl 1024 1024 370 36 48
    foreach ($ce in $cells) {
        Draw-GlowRect $gl ($ce[0] + 48) ($ce[1] + 48) 114 114 26
    }
    Draw-GlowRing $gl 1024 1024 44 22 26
    foreach ($br in $bars) {
        Draw-GlowRect $gl $br[0] $br[1] $br[2] $br[3] 24
    }

    # UI Icon
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.26; $cm.Matrix11 = 0.90; $cm.Matrix22 = 0.94; $cm.Matrix33 = 0.94
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 512 512 (Join-Path $bldDir 'SM_ArrayCore.png')
    Save-Downsampled $lite.Bmp 512 512 (Join-Path $bldDir 'SM_ArrayCore_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_ArrayCore.png')
}

# =========================================================================
# 8. SM_FoldUnit (Stage II, 1x2 -> N/S 288x544, E/W 544x288; 4x supersampled)
# =========================================================================
function Build-FoldUnitVariant([string]$dir) {
    $horiz = ($dir -eq 'east' -or $dir -eq 'west')
    $outW = if ($horiz) { 544 } else { 288 }
    $outH = if ($horiz) { 288 } else { 544 }
    $W = $outW * 4; $H = $outH * 4
    $base = New-Canvas $W $H
    $lite = New-Canvas $W $H
    $g = $base.G; $gl = $lite.G

    $m = 68
    # Shadow
    $bSh = New-Object System.Drawing.SolidBrush($C_SHAD)
    $pSh = New-ChamferPath ($m + 18) ($m + 28) ($W - $m * 2) ($H - $m * 2) 72
    $g.FillPath($bSh, $pSh); $pSh.Dispose(); $bSh.Dispose()

    # Plasteel-reinforced pressurized armored shell
    Fill-ChamferGrad $g $m $m ($W - $m * 2) ($H - $m * 2) 72 $C_PLASTEEL_LT $C_TITAN_DK 26 $C_INK
    Fill-ChamferGrad $g ($m + 52) ($m + 52) ($W - ($m + 52) * 2) ($H - ($m + 52) * 2) 44 $C_STEEL_MD $C_DARKBAY 16 $C_INK_SOFT

    Draw-Rivet $g ($m + 92) ($m + 92) 14
    Draw-Rivet $g ($W - $m - 92) ($m + 92) 14
    Draw-Rivet $g ($m + 92) ($H - $m - 92) 14
    Draw-Rivet $g ($W - $m - 92) ($H - $m - 92) 14

    $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    if (-not $horiz) {
        # 3 pressurized dual-chamber folding pods + twin luminous side rails
        $podX = $m + 146; $podW = $W - ($m + 146) * 2
        $startY = $m + 172; $podH = 496; $gap = 58
        for ($i = 0; $i -lt 3; $i++) {
            $py = $startY + $i * ($podH + $gap)
            Fill-ChamferGrad $g $podX $py $podW $podH 30 $C_DARKBAY $C_ABYSS 16 $C_INK
            # Twin folding chamber lids
            Fill-ChamferGrad $g ($podX + 34) ($py + 36) ($podW - 68) 190 18 $C_PLASTEEL_MD $C_STEEL_DK 12 $C_INK_SOFT
            Fill-ChamferGrad $g ($podX + 34) ($py + 270) ($podW - 68) 190 18 $C_PLASTEEL_MD $C_STEEL_DK 12 $C_INK_SOFT
            # Center folding seam glow bar
            $g.FillRectangle($bLed, ($podX + 64), ($py + 236), ($podW - 128), 24)
            Draw-GlowRect $gl ($podX + 64) ($py + 236) ($podW - 128) 24 22
        }
        # Twin vertical energy rails along left & right sides
        $railY = $m + 200; $railH = $H - ($m + 200) * 2
        $g.FillRectangle($bLed, ($m + 84), $railY, 34, $railH)
        $g.FillRectangle($bLed, ($W - $m - 118), $railY, 34, $railH)
        Draw-GlowRect $gl ($m + 84) $railY 34 $railH 22
        Draw-GlowRect $gl ($W - $m - 118) $railY 34 $railH 22

        $hy = if ($dir -eq 'south') { $H - $m - 122 } else { $m + 76 }
        Draw-HazardStrip $g ($m + 168) $hy ($W - ($m + 168) * 2) 50 28
    } else {
        # Horizontal 3 pressurized dual-chamber folding pods + twin horizontal rails
        $podY = $m + 146; $podH = $H - ($m + 146) * 2
        $startX = $m + 172; $podW = 496; $gap = 58
        for ($i = 0; $i -lt 3; $i++) {
            $px = $startX + $i * ($podW + $gap)
            Fill-ChamferGrad $g $px $podY $podW $podH 30 $C_DARKBAY $C_ABYSS 16 $C_INK
            Fill-ChamferGrad $g ($px + 36) ($podY + 34) 190 ($podH - 68) 18 $C_PLASTEEL_MD $C_STEEL_DK 12 $C_INK_SOFT
            Fill-ChamferGrad $g ($px + 270) ($podY + 34) 190 ($podH - 68) 18 $C_PLASTEEL_MD $C_STEEL_DK 12 $C_INK_SOFT
            $g.FillRectangle($bLed, ($px + 236), ($podY + 64), 24, ($podH - 128))
            Draw-GlowRect $gl ($px + 236) ($podY + 64) 24 ($podH - 128) 22
        }
        $railX = $m + 200; $railW = $W - ($m + 200) * 2
        $g.FillRectangle($bLed, $railX, ($m + 84), $railW, 34)
        $g.FillRectangle($bLed, $railX, ($H - $m - 118), $railW, 34)
        Draw-GlowRect $gl $railX ($m + 84) $railW 34 22
        Draw-GlowRect $gl $railX ($H - $m - 118) $railW 34 22

        $hx = if ($dir -eq 'east') { $W - $m - 122 } else { $m + 76 }
        Draw-HazardStrip $g $hx ($m + 168) 50 ($H - ($m + 168) * 2) 28
    }
    $bLed.Dispose()

    if ($dir -eq 'south') {
        $uiS = 1024
        $ui = New-Canvas $uiS $uiS
        $scale = 0.44
        $dw = [int]($W * $scale); $dh = [int]($H * $scale)
        $ox = [int](($uiS - $dw) / 2); $oy = [int](($uiS - $dh) / 2)
        $ui.G.DrawImage($base.Bmp, $ox, $oy, $dw, $dh)
        $cm = New-Object System.Drawing.Imaging.ColorMatrix
        $cm.Matrix00 = 0.26; $cm.Matrix11 = 0.90; $cm.Matrix22 = 0.94; $cm.Matrix33 = 0.95
        $ia = New-Object System.Drawing.Imaging.ImageAttributes
        $ia.SetColorMatrix($cm)
        $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle($ox, $oy, $dw, $dh)), 0, 0, $W, $H, [System.Drawing.GraphicsUnit]::Pixel, $ia)
        $ia.Dispose(); $ui.G.Dispose()
        Save-Downsampled $ui.Bmp 128 128 (Join-Path $uiDir 'SM_FoldUnit.png')
    }

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp $outW $outH (Join-Path $bldDir ("SM_FoldUnit_{0}.png" -f $dir))
    Save-Downsampled $lite.Bmp $outW $outH (Join-Path $bldDir ("SM_FoldUnit_{0}_light.png" -f $dir))
}

# =========================================================================
# 9. SM_PhaseMatrix (Stage III, 2x2 -> 512x512, 4x = 2048x2048)
# =========================================================================
function Build-PhaseMatrix {
    $S = 2048
    $base = New-Canvas $S $S
    $lite = New-Canvas $S $S
    $g = $base.G; $gl = $lite.G

    # Ground shadow
    $bSh = New-Object System.Drawing.SolidBrush($C_SHAD)
    $pSh = New-ChamferPath 108 132 1848 1848 260
    $g.FillPath($bSh, $pSh); $pSh.Dispose(); $bSh.Dispose()

    # Spacer-grade octagonal plasteel-titanium hull
    Fill-ChamferGrad $g 96 96 1856 1856 260 $C_PLASTEEL_LT $C_TITAN_DK 28 $C_INK
    Fill-ChamferGrad $g 196 196 1656 1656 220 $C_TITAN_DK $C_DARKBAY 20 $C_INK

    # 4 corner phase-capacitor towers with gold accent pins
    $towers = @(
        @(240, 240), @(1488, 240), @(240, 1488), @(1488, 1488)
    )
    foreach ($tw in $towers) {
        Fill-ChamferGrad $g $tw[0] $tw[1] 320 320 56 $C_PLASTEEL_MD $C_TITAN_DK 16 $C_INK
        Fill-ChamferGrad $g ($tw[0] + 68) ($tw[1] + 68) 184 184 32 $C_GOLD_LT $C_GOLD_DK 12 $C_INK
        Draw-Rivet $g ($tw[0] + 160) ($tw[1] + 160) 24
    }

    # Deep phase matrix chamber
    Fill-ChamferGrad $g 424 424 1200 1200 280 $C_ABYSS $C_DARKBAY 22 $C_INK

    # Outer octagonal phase conduit ring (base off-state + glow)
    $oct = @(
        (New-Object System.Drawing.PointF(760, 488)),
        (New-Object System.Drawing.PointF(1288, 488)),
        (New-Object System.Drawing.PointF(1560, 760)),
        (New-Object System.Drawing.PointF(1560, 1288)),
        (New-Object System.Drawing.PointF(1288, 1560)),
        (New-Object System.Drawing.PointF(760, 1560)),
        (New-Object System.Drawing.PointF(488, 1288)),
        (New-Object System.Drawing.PointF(488, 760))
    )
    $pOctOff = New-Object System.Drawing.Pen($C_LED_OFF, 36)
    $pOctOff.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPolygon($pOctOff, $oct)
    $pOctOff.Dispose()

    # Draw glowing octagon perimeter (hollow ring)
    foreach ($L in @( @{ w = 96; a = 28 }, @{ w = 64; a = 75 }, @{ w = 38; a = 170 }, @{ w = 24; a = 255 } )) {
        $pGlow = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb($L.a, 255, 255, 255), [float]$L.w)
        $pGlow.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $gl.DrawPolygon($pGlow, $oct)
        $pGlow.Dispose()
    }

    # 3x3 precision phase lattice grid in center
    $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    for ($r = 0; $r -lt 3; $r++) {
        for ($c = 0; $c -lt 3; $c++) {
            $cx = 682 + $c * 246; $cy = 682 + $r * 246
            Fill-ChamferGrad $g $cx $cy 192 192 26 $C_STEEL_MD $C_TITAN_DK 14 $C_INK
            $g.FillRectangle($bLed, ($cx + 38), ($cy + 38), 116, 116)
            Draw-GlowRect $gl ($cx + 42) ($cy + 42) 108 108 26
        }
    }

    # 4 cardinal alignment pylons pointing inward
    $pylons = @(
        @( (New-Object System.Drawing.PointF(944, 150)), (New-Object System.Drawing.PointF(1104, 150)), (New-Object System.Drawing.PointF(1060, 400)), (New-Object System.Drawing.PointF(988, 400)) ),
        @( (New-Object System.Drawing.PointF(944, 1898)), (New-Object System.Drawing.PointF(1104, 1898)), (New-Object System.Drawing.PointF(1060, 1648)), (New-Object System.Drawing.PointF(988, 1648)) ),
        @( (New-Object System.Drawing.PointF(150, 944)), (New-Object System.Drawing.PointF(150, 1104)), (New-Object System.Drawing.PointF(400, 1060)), (New-Object System.Drawing.PointF(400, 988)) ),
        @( (New-Object System.Drawing.PointF(1898, 944)), (New-Object System.Drawing.PointF(1898, 1104)), (New-Object System.Drawing.PointF(1648, 1060)), (New-Object System.Drawing.PointF(1648, 988)) )
    )
    $bPyl = New-Object System.Drawing.SolidBrush($C_PLASTEEL_LT)
    $pPyl = New-Object System.Drawing.Pen($C_INK, 16)
    foreach ($py in $pylons) {
        $g.FillPolygon($bPyl, $py)
        $g.DrawPolygon($pPyl, $py)
    }
    $bPyl.Dispose(); $pPyl.Dispose()

    # Cardinal emitter slits
    $slits = @(
        @(1006, 220, 36, 140), @(1006, 1688, 36, 140),
        @(220, 1006, 140, 36), @(1688, 1006, 140, 36)
    )
    foreach ($sl in $slits) {
        $g.FillRectangle($bLed, $sl[0], $sl[1], $sl[2], $sl[3])
        Draw-GlowRect $gl $sl[0] $sl[1] $sl[2] $sl[3] 22
    }
    $bLed.Dispose()

    # UI Icon
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.34; $cm.Matrix11 = 0.82; $cm.Matrix22 = 1.00; $cm.Matrix33 = 0.95
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 512 512 (Join-Path $bldDir 'SM_PhaseMatrix.png')
    Save-Downsampled $lite.Bmp 512 512 (Join-Path $bldDir 'SM_PhaseMatrix_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_PhaseMatrix.png')
}

# =========================================================================
# 10. SM_Singularity (Stage IV, 2x2 -> 512x512, 4x = 2048x2048)
# =========================================================================
function Build-Singularity {
    $S = 2048
    $base = New-Canvas $S $S
    $lite = New-Canvas $S $S
    $g = $base.G; $gl = $lite.G

    # Ground shadow
    $bSh = New-Object System.Drawing.SolidBrush($C_SHAD)
    $pSh = New-ChamferPath 96 124 1872 1872 340
    $g.FillPath($bSh, $pSh); $pSh.Dispose(); $bSh.Dispose()

    # Fortress-grade armored outer octagonal containment ring
    Fill-ChamferGrad $g 84 84 1880 1880 340 $C_PLASTEEL_LT $C_TITAN_DK 30 $C_INK
    Fill-ChamferGrad $g 184 184 1680 1680 300 $C_TITAN_DK $C_ABYSS 22 $C_INK

    # Heavy circular gold-trimmed magnetic torus housing
    $bTorus = New-Object System.Drawing.SolidBrush($C_STEEL_DK)
    $g.FillEllipse($bTorus, 256, 256, 1536, 1536)
    $bTorus.Dispose()
    $pGold = New-Object System.Drawing.Pen($C_GOLD_LT, 34)
    $g.DrawEllipse($pGold, 286, 286, 1476, 1476)
    $pGold.Dispose()
    $pInk = New-Object System.Drawing.Pen($C_INK, 22)
    $g.DrawEllipse($pInk, 256, 256, 1536, 1536)
    $g.DrawEllipse($pInk, 340, 340, 1368, 1368)
    $pInk.Dispose()

    # Deep abyssal gravitational containment well
    $bAbyss = New-Object System.Drawing.SolidBrush($C_ABYSS)
    $g.FillEllipse($bAbyss, 392, 392, 1264, 1264)
    $bAbyss.Dispose()

    # Concentric recessed accretion channels (off state on base)
    $pCh1 = New-Object System.Drawing.Pen($C_LED_OFF, 48)
    $g.DrawEllipse($pCh1, 474, 474, 1100, 1100)
    $pCh1.Dispose()
    $pCh2 = New-Object System.Drawing.Pen($C_LED_OFF, 36)
    $g.DrawEllipse($pCh2, 664, 664, 720, 720)
    $pCh2.Dispose()

    # 4 heavy diagonal containment yokes clamped onto the torus
    $state = $g.Save()
    for ($a = 45; $a -lt 360; $a += 90) {
        $g.TranslateTransform(1024, 1024)
        $g.RotateTransform($a)
        Fill-ChamferGrad $g -140 -860 280 340 34 $C_PLASTEEL_LT $C_TITAN_DK 18 $C_INK
        Fill-ChamferGrad $g -72 -810 144 190 18 $C_GOLD_LT $C_GOLD_DK 12 $C_INK
        Draw-Rivet $g -92 -580 16
        Draw-Rivet $g  92 -580 16
        $g.ResetTransform()
    }
    $g.Restore($state)

    # 4 cardinal stabilizer spires pointing toward event horizon
    $spires = @(
        @(968, 224, 112, 380), @(968, 1444, 112, 380),
        @(224, 968, 380, 112), @(1444, 968, 380, 112)
    )
    $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    foreach ($sp in $spires) {
        Fill-ChamferGrad $g $sp[0] $sp[1] $sp[2] $sp[3] 20 $C_PLASTEEL_MD $C_TITAN_DK 14 $C_INK
    }
    $g.FillRectangle($bLed, 1004, 290, 40, 270)
    $g.FillRectangle($bLed, 1004, 1488, 40, 270)
    $g.FillRectangle($bLed, 290, 1004, 270, 40)
    $g.FillRectangle($bLed, 1488, 1004, 270, 40)

    # Event horizon core chamber (dark obsidian center with hairline ring)
    $bCore = New-Object System.Drawing.SolidBrush($C_ABYSS)
    $g.FillEllipse($bCore, 824, 824, 400, 400)
    $bCore.Dispose()
    $pCoreRim = New-Object System.Drawing.Pen($C_GOLD_DK, 16)
    $g.DrawEllipse($pCoreRim, 824, 824, 400, 400)
    $pCoreRim.Dispose()
    $g.FillEllipse($bLed, 934, 934, 180, 180)
    $bLed.Dispose()

    # === Breathing Light Overlay (dual accretion rings + stabilizer beams + radiant singularity core) ===
    Draw-GlowRing $gl 1024 1024 550 38 56
    Draw-GlowRing $gl 1024 1024 360 30 48
    Draw-GlowRing $gl 1024 1024 145 24 44
    Draw-GlowRect $gl 1004 290 40 270 24
    Draw-GlowRect $gl 1004 1488 40 270 24
    Draw-GlowRect $gl 290 1004 270 40 24
    Draw-GlowRect $gl 1488 1004 270 40 24

    # Radiant core pinpoint
    $bGlow1 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(70, 255, 255, 255))
    $gl.FillEllipse($bGlow1, 864, 864, 320, 320)
    $bGlow1.Dispose()
    $bGlow2 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(180, 255, 255, 255))
    $gl.FillEllipse($bGlow2, 924, 924, 200, 200)
    $bGlow2.Dispose()
    $bGlow3 = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
    $gl.FillEllipse($bGlow3, 964, 964, 120, 120)
    $bGlow3.Dispose()

    # UI Icon
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.52; $cm.Matrix11 = 0.86; $cm.Matrix22 = 1.00; $cm.Matrix33 = 0.96
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 512 512 (Join-Path $bldDir 'SM_Singularity.png')
    Save-Downsampled $lite.Bmp 512 512 (Join-Path $bldDir 'SM_Singularity_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_Singularity.png')
}

function Build-FloorAnchor {
    $S = 1024
    $base = New-Canvas $S $S; $g = $base.G
    $lite = New-Canvas $S $S; $gl = $lite.G

    # Low-profile recessed military floor plate (flush with floor, subtle rim)
    Fill-ChamferGrad $g 76 76 872 872 72 $C_STEEL_DK $C_DARKBAY 16 $C_INK
    Fill-ChamferGrad $g 128 128 768 768 54 $C_RECESSED $C_DARKBAY 10 $C_INK_SOFT

    # Corner mounting bolts + amber alignment ticks
    foreach ($pt in @(@(168,168), @(856,168), @(168,856), @(856,856))) {
        Draw-Rivet $g $pt[0] $pt[1] 24
    }
    $bAm = New-Object System.Drawing.SolidBrush($C_AMBER)
    $g.FillRectangle($bAm, 456, 98, 112, 22)
    $g.FillRectangle($bAm, 456, 904, 112, 22)
    $g.FillRectangle($bAm, 98, 456, 22, 112)
    $g.FillRectangle($bAm, 904, 456, 22, 112)
    $bAm.Dispose()

    # Recessed circular emitter pad
    $bPad = New-Object System.Drawing.SolidBrush($C_ABYSS)
    $g.FillEllipse($bPad, 236, 236, 552, 552)
    $bPad.Dispose()
    $pRim = New-Object System.Drawing.Pen($C_STEEL_LT, 18)
    $g.DrawEllipse($pRim, 236, 236, 552, 552)
    $pRim.Dispose()

    # Inner dark LED ring + center beacon socket
    $pLedOff = New-Object System.Drawing.Pen($C_LED_OFF, 30)
    $g.DrawEllipse($pLedOff, 306, 306, 412, 412)
    $pLedOff.Dispose()
    $bCen = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    $g.FillEllipse($bCen, 444, 444, 136, 136)
    $bCen.Dispose()

    # Breathing light overlay: clean floor ring + center pad + 4 corner status pips
    Draw-GlowRing $gl 512 512 206 24 30
    Draw-GlowRing $gl 512 512 68 18 24
    foreach ($pt in @(@(228,228), @(796,228), @(228,796), @(796,796))) {
        Draw-GlowRect $gl ($pt[0] - 14) ($pt[1] - 14) 28 28 16
    }

    # UI Icon (composite base + cyan tinted glow)
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.28; $cm.Matrix11 = 0.92; $cm.Matrix22 = 0.84; $cm.Matrix33 = 0.95
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 256 256 (Join-Path $bldDir 'SM_FloorAnchor.png')
    Save-Downsampled $lite.Bmp 256 256 (Join-Path $bldDir 'SM_FloorAnchor_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_FloorAnchor.png')
}

function Draw-GravWallTile([System.Drawing.Graphics]$g, [float]$ox, [float]$oy, [float]$T, [int]$mask) {
    $hasN = (($mask -band 1) -ne 0)
    $hasE = (($mask -band 2) -ne 0)
    $hasS = (($mask -band 4) -ne 0)
    $hasW = (($mask -band 8) -ne 0)

    $pad = $T * 0.08
    $x0 = if ($hasW) { $ox } else { $ox + $pad }
    $y0 = if ($hasN) { $oy } else { $oy + $pad }
    $x1 = if ($hasE) { $ox + $T } else { $ox + $T - $pad }
    $y1 = if ($hasS) { $oy + $T } else { $oy + $T - $pad }
    $w = $x1 - $x0
    $h = $y1 - $y0

    # Armored bulkhead body (spacer titanium + plasteel trim)
    $rect = New-Object System.Drawing.RectangleF($x0, $y0, $w, $h)
    $brBody = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $C_PLASTEEL_MD, $C_TITAN_DK, 90.0)
    $g.FillRectangle($brBody, $rect)
    $brBody.Dispose()

    # Inner recessed armor plate
    $inPad = $T * 0.14
    $ix0 = if ($hasW) { $ox } else { $ox + $inPad }
    $iy0 = if ($hasN) { $oy } else { $oy + $inPad }
    $ix1 = if ($hasE) { $ox + $T } else { $ox + $T - $inPad }
    $iy1 = if ($hasS) { $oy + $T } else { $oy + $T - $inPad }
    $brIn = New-Object System.Drawing.SolidBrush($C_STEEL_DK)
    $g.FillRectangle($brIn, $ix0, $iy0, ($ix1 - $ix0), ($iy1 - $iy0))
    $brIn.Dispose()

    # Outer dark ink borders on unconnected edges + specular rim highlight
    $pInk = New-Object System.Drawing.Pen($C_INK, ($T * 0.032))
    $pRim = New-Object System.Drawing.Pen($C_PLASTEEL_LT, ($T * 0.016))
    if (-not $hasN) {
        $g.DrawLine($pInk, $x0, $y0, $x1, $y0)
        $g.DrawLine($pRim, $x0 + $T * 0.04, $y0 + $T * 0.03, $x1 - $T * 0.04, $y0 + $T * 0.03)
    }
    if (-not $hasS) { $g.DrawLine($pInk, $x0, $y1, $x1, $y1) }
    if (-not $hasW) {
        $g.DrawLine($pInk, $x0, $y0, $x0, $y1)
        $g.DrawLine($pRim, $x0 + $T * 0.03, $y0 + $T * 0.04, $x0 + $T * 0.03, $y1 - $T * 0.04)
    }
    if (-not $hasE) { $g.DrawLine($pInk, $x1, $y0, $x1, $y1) }
    $pInk.Dispose(); $pRim.Dispose()

    # Structural bulkhead conduit spine along connected axes
    $bSpine = New-Object System.Drawing.SolidBrush($C_DARKBAY)
    $spineW = $T * 0.16
    if ($hasN) { $g.FillRectangle($bSpine, ($ox + ($T - $spineW) * 0.5), $oy, $spineW, ($T * 0.5)) }
    if ($hasS) { $g.FillRectangle($bSpine, ($ox + ($T - $spineW) * 0.5), ($oy + $T * 0.5), $spineW, ($T * 0.5)) }
    if ($hasW) { $g.FillRectangle($bSpine, $ox, ($oy + ($T - $spineW) * 0.5), ($T * 0.5), $spineW) }
    if ($hasE) { $g.FillRectangle($bSpine, ($ox + $T * 0.5), ($oy + ($T - $spineW) * 0.5), ($T * 0.5), $spineW) }
    $bSpine.Dispose()

    # Central phase-storage cell module + dark LED bar
    $mod = $T * 0.44
    $mx = $ox + ($T - $mod) * 0.5
    $my = $oy + ($T - $mod) * 0.5
    Fill-ChamferGrad $g $mx $my $mod $mod ($T * 0.05) $C_STEEL_MD $C_DARKBAY ($T * 0.018) $C_INK
    $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    $g.FillRectangle($bLed, ($ox + $T * 0.36), ($oy + $T * 0.46), ($T * 0.28), ($T * 0.08))
    $bLed.Dispose()

    # Corner rivets inside module
    $r = $T * 0.022
    Draw-Rivet $g ($mx + $T * 0.06) ($my + $T * 0.06) $r
    Draw-Rivet $g ($mx + $mod - $T * 0.06) ($my + $T * 0.06) $r
    Draw-Rivet $g ($mx + $T * 0.06) ($my + $mod - $T * 0.06) $r
    Draw-Rivet $g ($mx + $mod - $T * 0.06) ($my + $mod - $T * 0.06) $r
}

function Build-GravWall {
    # 16-tile linked atlas (4x4 grid, 512px per tile -> 2048x2048 -> 1024x1024)
    $tile = 512
    $A = $tile * 4
    $atlas = New-Canvas $A $A; $ga = $atlas.G
    for ($mask = 0; $mask -lt 16; $mask++) {
        $col = $mask % 4
        $gdiRow = 3 - [int][Math]::Floor($mask / 4)
        Draw-GravWallTile $ga ($col * $tile) ($gdiRow * $tile) $tile $mask
    }
    $ga.Dispose()
    Save-Downsampled $atlas.Bmp 1024 1024 (Join-Path $bldDir 'SM_GravWall_Atlas.png')

    # Breathing light overlay (1x1 centered status bar + twin phase pips)
    $S = 1024
    $lite = New-Canvas $S $S; $gl = $lite.G
    Draw-GlowRect $gl 368 472 288 80 26
    Draw-GlowRect $gl 308 492 32 40 16
    Draw-GlowRect $gl 684 492 32 40 16
    $gl.Dispose()

    # UI Icon (horizontal linked bulkhead mask=10 E+W + cyan-blue phase glow)
    $ui = New-Canvas $S $S
    Draw-GravWallTile $ui.G 0 0 $S 10
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.34; $cm.Matrix11 = 0.86; $cm.Matrix22 = 1.00; $cm.Matrix33 = 0.96
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    Save-Downsampled $lite.Bmp 256 256 (Join-Path $bldDir 'SM_GravWall_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_GravWall.png')
}

function Build-GravPort {
    $S = 1024
    $base = New-Canvas $S $S; $g = $base.G
    $lite = New-Canvas $S $S; $gl = $lite.G

    # Full-tile heavy airtight bulkhead armor block
    $rect = New-Object System.Drawing.RectangleF(12, 12, 1000, 1000)
    $brOuter = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $C_PLASTEEL_LT, $C_TITAN_DK, 90.0)
    $g.FillRectangle($brOuter, $rect)
    $brOuter.Dispose()
    $pOuter = New-Object System.Drawing.Pen($C_INK, 26)
    $g.DrawRectangle($pOuter, 12, 12, 1000, 1000)
    $pOuter.Dispose()

    # Recessed armored dispenser housing
    Fill-ChamferGrad $g 92 92 840 840 64 $C_STEEL_DK $C_DARKBAY 18 $C_INK
    Fill-ChamferGrad $g 150 150 724 724 46 $C_RECESSED $C_ABYSS 12 $C_INK_SOFT

    # Top and bottom amber hazard bulkhead trim
    Draw-HazardStrip $g 256 108 512 42 28
    Draw-HazardStrip $g 256 874 512 42 28

    # Heavy corner bolts
    foreach ($pt in @(@(138,138), @(886,138), @(138,886), @(886,886))) {
        Draw-Rivet $g $pt[0] $pt[1] 28
    }

    # Gold-accented mini-core ring + recessed terminal aperture
    $pGold = New-Object System.Drawing.Pen($C_GOLD_LT, 22)
    $g.DrawEllipse($pGold, 252, 252, 520, 520)
    $pGold.Dispose()
    $bCore = New-Object System.Drawing.SolidBrush($C_ABYSS)
    $g.FillEllipse($bCore, 274, 274, 476, 476)
    $bCore.Dispose()

    # Dark LED core ring + side dispenser bars
    $pLedOff = New-Object System.Drawing.Pen($C_LED_OFF, 34)
    $g.DrawEllipse($pLedOff, 326, 326, 372, 372)
    $pLedOff.Dispose()
    $bBar = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    $g.FillRectangle($bBar, 174, 384, 48, 256)
    $g.FillRectangle($bBar, 802, 384, 48, 256)
    $g.FillEllipse($bBar, 448, 448, 128, 128)
    $bBar.Dispose()

    # Breathing light overlay: mini-core ring + center node + twin bulkhead port bars
    Draw-GlowRing $gl 512 512 186 28 32
    Draw-GlowRing $gl 512 512 64 20 24
    Draw-GlowRect $gl 178 392 40 240 20
    Draw-GlowRect $gl 806 392 40 240 20

    # UI Icon
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.30; $cm.Matrix11 = 0.94; $cm.Matrix22 = 0.96; $cm.Matrix33 = 0.96
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 256 256 (Join-Path $bldDir 'SM_GravPort.png')
    Save-Downsampled $lite.Bmp 256 256 (Join-Path $bldDir 'SM_GravPort_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_GravPort.png')
}

function Build-BlackboxPod {
    $S = 1024
    $base = New-Canvas $S $S; $g = $base.G
    $lite = New-Canvas $S $S; $gl = $lite.G

    # Drop shadow
    $bShad = New-Object System.Drawing.SolidBrush($C_SHAD)
    $g.FillEllipse($bShad, 118, 152, 788, 788)
    $bShad.Dispose()

    # Heavy octagonal titanium shock-absorbing crash frame
    Fill-ChamferGrad $g 112 112 800 800 185 $C_TITAN_DK $C_DARKBAY 24 $C_INK
    Fill-ChamferGrad $g 178 178 668 668 140 $C_AMBER $C_AMBER_DK 18 $C_INK

    # Armored impact ribs & hazard bands
    Draw-HazardStrip $g 292 198 440 44 26
    Draw-HazardStrip $g 292 782 440 44 26

    # Central dark titanium vault core
    Fill-ChamferGrad $g 268 268 488 488 96 $C_STEEL_MD $C_DARKBAY 18 $C_INK
    $bAb = New-Object System.Drawing.SolidBrush($C_ABYSS)
    $g.FillEllipse($bAb, 336, 336, 352, 352)
    $bAb.Dispose()

    # Heavy reinforcement bolts
    foreach ($pt in @(@(238,238), @(786,238), @(238,786), @(786,786))) {
        Draw-Rivet $g $pt[0] $pt[1] 28
    }

    # Unlit emergency transponder ring + center beacon
    $pOff = New-Object System.Drawing.Pen($C_LED_OFF, 30)
    $g.DrawEllipse($pOff, 372, 372, 280, 280)
    $pOff.Dispose()
    $bOff = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    $g.FillEllipse($bOff, 456, 456, 112, 112)
    $bOff.Dispose()

    # Emergency beacon glow overlay
    Draw-GlowRing $gl 512 512 140 26 32
    Draw-GlowRing $gl 512 512 56 20 26
    foreach ($pt in @(@(512,162), @(512,862), @(162,512), @(862,512))) {
        Draw-GlowRect $gl ($pt[0] - 20) ($pt[1] - 20) 40 40 18
    }

    # UI Icon (amber-orange emergency beacon tint)
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.98; $cm.Matrix11 = 0.66; $cm.Matrix22 = 0.16; $cm.Matrix33 = 0.96
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 256 256 (Join-Path $bldDir 'SM_BlackboxPod.png')
    Save-Downsampled $lite.Bmp 256 256 (Join-Path $bldDir 'SM_BlackboxPod_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_BlackboxPod.png')
}

function Build-AmmoPylon {
    $S = 1024
    $base = New-Canvas $S $S; $g = $base.G
    $lite = New-Canvas $S $S; $gl = $lite.G

    # Drop shadow
    $bShad = New-Object System.Drawing.SolidBrush($C_SHAD)
    $g.FillEllipse($bShad, 114, 148, 796, 796)
    $bShad.Dispose()

    # Heavy military-olive & gunmetal armored turret-support plinth
    Fill-ChamferGrad $g 98 98 828 828 140 $C_OLIVE_LT $C_OLIVE_DK 24 $C_INK
    Fill-ChamferGrad $g 164 164 696 696 108 $C_STEEL_MD $C_DARKBAY 18 $C_INK

    # 4 directional ammo-feed radiator fins (N/E/S/W)
    Fill-ChamferGrad $g 442 74 140 160 22 $C_STEEL_LT $C_STEEL_DK 14 $C_INK
    Fill-ChamferGrad $g 442 790 140 160 22 $C_STEEL_LT $C_STEEL_DK 14 $C_INK
    Fill-ChamferGrad $g 74 442 160 140 22 $C_STEEL_LT $C_STEEL_DK 14 $C_INK
    Fill-ChamferGrad $g 790 442 160 140 22 $C_STEEL_LT $C_STEEL_DK 14 $C_INK

    # Corner armor rivets
    foreach ($pt in @(@(216,216), @(808,216), @(216,808), @(808,808))) {
        Draw-Rivet $g $pt[0] $pt[1] 28
    }

    # Central brass/amber munitions coil housing
    $pGold = New-Object System.Drawing.Pen($C_AMBER, 26)
    $g.DrawEllipse($pGold, 260, 260, 504, 504)
    $pGold.Dispose()
    $bCore = New-Object System.Drawing.SolidBrush($C_ABYSS)
    $g.FillEllipse($bCore, 286, 286, 452, 452)
    $bCore.Dispose()

    # Dark LED emitter ring + 4 radial feed vents + center core
    $pOff = New-Object System.Drawing.Pen($C_LED_OFF, 30)
    $g.DrawEllipse($pOff, 336, 336, 352, 352)
    $pOff.Dispose()
    $bOff = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    $g.FillEllipse($bOff, 444, 444, 136, 136)
    $g.FillRectangle($bOff, 488, 120, 48, 80)
    $g.FillRectangle($bOff, 488, 824, 48, 80)
    $g.FillRectangle($bOff, 120, 488, 80, 48)
    $g.FillRectangle($bOff, 824, 488, 80, 48)
    $bOff.Dispose()

    # Breathing light overlay: munitions ring + center emitter + 4 fin strips
    Draw-GlowRing $gl 512 512 176 26 30
    Draw-GlowRing $gl 512 512 68 20 24
    Draw-GlowRect $gl 494 128 36 64 16
    Draw-GlowRect $gl 494 832 36 64 16
    Draw-GlowRect $gl 128 494 64 36 16
    Draw-GlowRect $gl 832 494 64 36 16

    # UI Icon (tactical amber-gold tint)
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.96; $cm.Matrix11 = 0.72; $cm.Matrix22 = 0.22; $cm.Matrix33 = 0.96
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 256 256 (Join-Path $bldDir 'SM_AmmoPylon.png')
    Save-Downsampled $lite.Bmp 256 256 (Join-Path $bldDir 'SM_AmmoPylon_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_AmmoPylon.png')
}

function Build-DecoyCore {
    $S = 2048
    $base = New-Canvas $S $S; $g = $base.G
    $lite = New-Canvas $S $S; $gl = $lite.G

    # Heavy bunker shadow
    $bShad = New-Object System.Drawing.SolidBrush($C_SHAD)
    $g.FillRectangle($bShad, 140, 190, 1768, 1768)
    $bShad.Dispose()

    # Thick reactive-armor outer hull (2,200 HP fortress decoy)
    Fill-ChamferGrad $g 128 128 1792 1792 210 $C_TITAN_DK $C_DARKBAY 38 $C_INK
    Fill-ChamferGrad $g 220 220 1608 1608 160 $C_STEEL_DK $C_RECESSED 26 $C_INK

    # 4 corner reactive armor blocks
    foreach ($blk in @(@(240,240), @(1420,240), @(240,1420), @(1420,1420))) {
        Fill-ChamferGrad $g $blk[0] $blk[1] 388 388 54 $C_STEEL_LT $C_STEEL_DK 22 $C_INK
        Draw-Rivet $g ($blk[0] + 66) ($blk[1] + 66) 26
        Draw-Rivet $g ($blk[0] + 322) ($blk[1] + 322) 26
    }

    # Hazard warning strips on 4 sides
    Draw-HazardStrip $g 684 214 680 68 42
    Draw-HazardStrip $g 684 1766 680 68 42

    # Central decoy electromagnetic emitter dish
    $bDish = New-Object System.Drawing.SolidBrush($C_ABYSS)
    $g.FillEllipse($bDish, 524, 524, 1000, 1000)
    $bDish.Dispose()
    $pArm = New-Object System.Drawing.Pen($C_PLASTEEL_LT, 36)
    $g.DrawEllipse($pArm, 524, 524, 1000, 1000)
    $pArm.Dispose()

    # Unlit crimson beacon rings + crosshair emitter bars
    $pOff = New-Object System.Drawing.Pen($C_LED_OFF, 44)
    $g.DrawEllipse($pOff, 634, 634, 780, 780)
    $g.DrawEllipse($pOff, 784, 784, 480, 480)
    $pOff.Dispose()
    $bOff = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    $g.FillEllipse($bOff, 924, 924, 200, 200)
    $g.FillRectangle($bOff, 990, 356, 68, 180)
    $g.FillRectangle($bOff, 990, 1512, 68, 180)
    $g.FillRectangle($bOff, 356, 990, 180, 68)
    $g.FillRectangle($bOff, 1512, 990, 180, 68)
    $bOff.Dispose()

    # Decoy breathing light overlay (outer ring, inner ring, center beacon, 4 directional bars)
    Draw-GlowRing $gl 1024 1024 390 38 48
    Draw-GlowRing $gl 1024 1024 240 30 38
    Draw-GlowRing $gl 1024 1024 100 28 36
    Draw-GlowRect $gl 996 368 56 156 26
    Draw-GlowRect $gl 996 1524 56 156 26
    Draw-GlowRect $gl 368 996 156 56 26
    Draw-GlowRect $gl 1524 996 156 56 26

    # UI Icon (crimson-magenta decoy signature tint)
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.96; $cm.Matrix11 = 0.28; $cm.Matrix22 = 0.42; $cm.Matrix33 = 0.96
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 512 512 (Join-Path $bldDir 'SM_DecoyCore.png')
    Save-Downsampled $lite.Bmp 512 512 (Join-Path $bldDir 'SM_DecoyCore_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_DecoyCore.png')
}

function Build-MechModBay {
    $S = 2048
    $base = New-Canvas $S $S; $g = $base.G
    $lite = New-Canvas $S $S; $gl = $lite.G

    # Ground shadow
    $bShad = New-Object System.Drawing.SolidBrush($C_SHAD)
    $g.FillRectangle($bShad, 118, 138, 1812, 1812)
    $bShad.Dispose()

    # Outer heavy gantry frame (2x2 military-industrial mech bay)
    Fill-ChamferGrad $g 120 120 1808 1808 180 $C_TITAN_DK $C_DARKBAY 36 $C_INK
    Fill-ChamferGrad $g 210 210 1628 1628 130 $C_RECESSED $C_DARKBAY 24 $C_INK

    # Top and bottom hazard guide rails
    Draw-HazardStrip $g 440 214 1168 64 42
    Draw-HazardStrip $g 440 1770 1168 64 42

    # 4 corner hydraulic locking clamps
    foreach ($blk in @(@(228,228), @(1480,228), @(228,1480), @(1480,1480))) {
        Fill-ChamferGrad $g $blk[0] $blk[1] 340 340 48 $C_STEEL_LT $C_STEEL_DK 22 $C_INK
        Draw-Rivet $g ($blk[0] + 62) ($blk[1] + 62) 24
        Draw-Rivet $g ($blk[0] + 278) ($blk[1] + 278) 24
    }

    # Left & right articulated servicing gantry rails
    Fill-ChamferGrad $g 228 620 220 808 32 $C_OLIVE_LT $C_OLIVE_DK 20 $C_INK
    Fill-ChamferGrad $g 1600 620 220 808 32 $C_OLIVE_LT $C_OLIVE_DK 20 $C_INK
    $pRail = New-Object System.Drawing.Pen($C_PLASTEEL_LT, 18)
    $g.DrawLine($pRail, 338, 670, 338, 1378)
    $g.DrawLine($pRail, 1710, 670, 1710, 1378)
    $pRail.Dispose()

    # Central rotating mech docking turntable
    $bPit = New-Object System.Drawing.SolidBrush($C_ABYSS)
    $g.FillEllipse($bPit, 494, 494, 1060, 1060)
    $bPit.Dispose()
    $bDeck = New-Object System.Drawing.SolidBrush($C_STEEL_DK)
    $g.FillEllipse($bDeck, 554, 554, 940, 940)
    $bDeck.Dispose()
    $pRing = New-Object System.Drawing.Pen($C_PLASTEEL_LT, 30)
    $g.DrawEllipse($pRing, 514, 514, 1020, 1020)
    $pRing.Dispose()

    # Alignment crosshair & footpad slots on turntable
    $pCross = New-Object System.Drawing.Pen($C_DARKBAY, 28)
    $g.DrawLine($pCross, 1024, 584, 1024, 1464)
    $g.DrawLine($pCross, 584, 1024, 1464, 1024)
    $pCross.Dispose()
    Fill-ChamferGrad $g 724 844 210 360 28 $C_STEEL_MD $C_RECESSED 16 $C_INK
    Fill-ChamferGrad $g 1114 844 210 360 28 $C_STEEL_MD $C_RECESSED 16 $C_INK

    # Unlit LED channels (docking ring + 4 clamp beacons + side telemetry bars)
    $pOff = New-Object System.Drawing.Pen($C_LED_OFF, 34)
    $g.DrawEllipse($pOff, 614, 614, 820, 820)
    $pOff.Dispose()
    $bOff = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    foreach ($pt in @(@(368,368), @(1620,368), @(368,1620), @(1620,1620))) {
        $g.FillEllipse($bOff, $pt[0], $pt[1], 60, 60)
    }
    $g.FillRectangle($bOff, 290, 740, 36, 568)
    $g.FillRectangle($bOff, 1722, 740, 36, 568)
    $bOff.Dispose()

    # Emissive breathing light overlay
    Draw-GlowRing $gl 1024 1024 410 28 38
    foreach ($pt in @(@(398,398), @(1650,398), @(398,1650), @(1650,1650))) {
        Draw-GlowRing $gl $pt[0] $pt[1] 28 18 28
    }
    Draw-GlowRect $gl 294 748 28 552 22
    Draw-GlowRect $gl 1726 748 28 552 22

    # UI Icon with cyan mech-bay tint
    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.24; $cm.Matrix11 = 0.88; $cm.Matrix22 = 0.96; $cm.Matrix33 = 0.96
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 512 512 (Join-Path $bldDir 'SM_MechModBay.png')
    Save-Downsampled $lite.Bmp 512 512 (Join-Path $bldDir 'SM_MechModBay_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_MechModBay.png')
}

function Build-SupplyCrateVariant([string]$dir) {
    $horiz = ($dir -eq 'east' -or $dir -eq 'west')
    $outW = if ($horiz) { 544 } else { 288 }
    $outH = if ($horiz) { 288 } else { 544 }
    $W = $outW * 4; $H = $outH * 4
    $base = New-Canvas $W $H
    $lite = New-Canvas $W $H
    $g = $base.G; $gl = $lite.G

    $m = 72
    $bSh = New-Object System.Drawing.SolidBrush($C_SHAD)
    $pSh = New-ChamferPath ($m + 18) ($m + 28) ($W - $m * 2) ($H - $m * 2) 64
    $g.FillPath($bSh, $pSh); $pSh.Dispose(); $bSh.Dispose()

    # Tactical armored expedition supply crate (DMS military olive-slate + reinforced corner bumpers)
    $cOliveLt = [System.Drawing.Color]::FromArgb(255, 118, 134, 126)
    $cOliveDk = [System.Drawing.Color]::FromArgb(255, 58, 70, 66)
    Fill-ChamferGrad $g $m $m ($W - $m * 2) ($H - $m * 2) 64 $cOliveLt $cOliveDk 26 $C_INK
    Fill-ChamferGrad $g ($m + 54) ($m + 54) ($W - ($m + 54) * 2) ($H - ($m + 54) * 2) 40 $C_STEEL_MD $C_DARKBAY 16 $C_INK_SOFT

    Draw-Rivet $g ($m + 96) ($m + 96) 15
    Draw-Rivet $g ($W - $m - 96) ($m + 96) 15
    Draw-Rivet $g ($m + 96) ($H - $m - 96) 15
    Draw-Rivet $g ($W - $m - 96) ($H - $m - 96) 15

    $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    if (-not $horiz) {
        # Twin tactical ammo/ration lids + central quantum beacon transceiver
        Fill-ChamferGrad $g ($m + 120) ($m + 140) ($W - ($m + 120) * 2) 640 32 $C_STEEL_LT $C_STEEL_DK 14 $C_INK
        Fill-ChamferGrad $g ($m + 120) ($H - $m - 780) ($W - ($m + 120) * 2) 640 32 $C_STEEL_LT $C_STEEL_DK 14 $C_INK
        # Central quantum beacon ring
        $cx = [int]($W / 2); $cy = [int]($H / 2)
        Fill-ChamferGrad $g ($cx - 210) ($cy - 140) 420 280 28 $C_DARKBAY $C_ABYSS 14 $C_INK
        $g.FillEllipse($bLed, $cx - 64, $cy - 64, 128, 128)
        Draw-GlowRing $gl $cx $cy 64 22 30
        Draw-GlowRect $gl ($m + 78) ($m + 220) 24 ($H - ($m + 220) * 2) 18
        Draw-GlowRect $gl ($W - $m - 102) ($m + 220) 24 ($H - ($m + 220) * 2) 18
    } else {
        Fill-ChamferGrad $g ($m + 140) ($m + 120) 640 ($H - ($m + 120) * 2) 32 $C_STEEL_LT $C_STEEL_DK 14 $C_INK
        Fill-ChamferGrad $g ($W - $m - 780) ($m + 120) 640 ($H - ($m + 120) * 2) 32 $C_STEEL_LT $C_STEEL_DK 14 $C_INK
        $cx = [int]($W / 2); $cy = [int]($H / 2)
        Fill-ChamferGrad $g ($cx - 140) ($cy - 210) 280 420 28 $C_DARKBAY $C_ABYSS 14 $C_INK
        $g.FillEllipse($bLed, $cx - 64, $cy - 64, 128, 128)
        Draw-GlowRing $gl $cx $cy 64 22 30
        Draw-GlowRect $gl ($m + 220) ($m + 78) ($W - ($m + 220) * 2) 24 18
        Draw-GlowRect $gl ($m + 220) ($H - $m - 102) ($W - ($m + 220) * 2) 24 18
    }
    $bLed.Dispose()
    $g.Dispose(); $gl.Dispose()

    if ($dir -eq 'east') {
        $ui = New-Canvas 512 512
        $ui.G.DrawImage($base.Bmp, 16, 120, 480, 272)
        $cm = New-Object System.Drawing.Imaging.ColorMatrix
        $cm.Matrix00 = 0.28; $cm.Matrix11 = 0.94; $cm.Matrix22 = 0.62; $cm.Matrix33 = 0.96
        $ia = New-Object System.Drawing.Imaging.ImageAttributes
        $ia.SetColorMatrix($cm)
        $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(16, 120, 480, 272)), 0, 0, $W, $H, [System.Drawing.GraphicsUnit]::Pixel, $ia)
        $ia.Dispose(); $ui.G.Dispose()
        Save-Downsampled $ui.Bmp 128 128 (Join-Path $uiDir 'SM_SupplyCrate.png')
    }

    Save-Downsampled $base.Bmp $outW $outH (Join-Path $bldDir "SM_SupplyCrate_$dir.png")
    Save-Downsampled $lite.Bmp $outW $outH (Join-Path $bldDir "SM_SupplyCrate_${dir}_light.png")
}

# =========================================================================
# 17. SM_PodLoader (Stage III, 1x1 -> 256x256, 4x = 1024x1024)
# =========================================================================
function Build-PodLoader {
    $S = 1024
    $base = New-Canvas $S $S
    $lite = New-Canvas $S $S
    $g = $base.G; $gl = $lite.G

    $bSh = New-Object System.Drawing.SolidBrush($C_SHAD)
    $pSh = New-ChamferPath 82 96 876 876 116
    $g.FillPath($bSh, $pSh); $pSh.Dispose(); $bSh.Dispose()

    # Heavy plasteel-steel tactical catapult base
    Fill-ChamferGrad $g 72 72 880 880 116 $C_PLASTEEL_LT $C_TITAN_DK 22 $C_INK
    Fill-ChamferGrad $g 144 144 736 736 84 $C_STEEL_MD $C_DARKBAY 16 $C_INK_SOFT

    # Corner bolts + hazard rail strips
    Draw-Rivet $g 128 128 14
    Draw-Rivet $g 896 128 14
    Draw-Rivet $g 128 896 14
    Draw-Rivet $g 896 896 14
    Draw-HazardStrip $g 220 816 584 42 26

    # Central electromagnetic catapult launcher cradle + twin rail arms
    Fill-ChamferGrad $g 230 220 140 540 24 $C_STEEL_LT $C_STEEL_DK 14 $C_INK
    Fill-ChamferGrad $g 654 220 140 540 24 $C_STEEL_LT $C_STEEL_DK 14 $C_INK
    Fill-ChamferGrad $g 370 250 284 480 34 $C_DARKBAY $C_ABYSS 16 $C_INK

    # Directional launch chevron emitter core
    $bLed = New-Object System.Drawing.SolidBrush($C_LED_OFF)
    $g.FillRectangle($bLed, 278, 260, 44, 460)
    $g.FillRectangle($bLed, 702, 260, 44, 460)
    $g.FillEllipse($bLed, 436, 414, 152, 152)
    $bLed.Dispose()

    # Breathing light overlay (cyan-blue rail rails + emitter ring)
    Draw-GlowRect $gl 278 260 44 460 22
    Draw-GlowRect $gl 702 260 44 460 22
    Draw-GlowRing $gl 512 490 76 24 32

    $ui = New-Canvas $S $S
    $ui.G.DrawImage($base.Bmp, 0, 0)
    $cm = New-Object System.Drawing.Imaging.ColorMatrix
    $cm.Matrix00 = 0.24; $cm.Matrix11 = 0.82; $cm.Matrix22 = 1.00; $cm.Matrix33 = 0.96
    $ia = New-Object System.Drawing.Imaging.ImageAttributes
    $ia.SetColorMatrix($cm)
    $ui.G.DrawImage($lite.Bmp, (New-Object System.Drawing.Rectangle(0, 0, $S, $S)), 0, 0, $S, $S, [System.Drawing.GraphicsUnit]::Pixel, $ia)
    $ia.Dispose(); $ui.G.Dispose()

    $g.Dispose(); $gl.Dispose()
    Save-Downsampled $base.Bmp 256 256 (Join-Path $bldDir 'SM_PodLoader.png')
    Save-Downsampled $lite.Bmp 256 256 (Join-Path $bldDir 'SM_PodLoader_light.png')
    Save-Downsampled $ui.Bmp   128 128 (Join-Path $uiDir  'SM_PodLoader.png')
}

Write-Host 'Generating DMS 4x supersampled vector textures...'
Build-ProtoCore
foreach ($d in 'north', 'south', 'east', 'west') { Build-FieldRackVariant $d }
Build-Hopper
foreach ($d in 'north', 'south', 'east', 'west') { Build-TerminalVariant $d }
foreach ($d in 'north', 'south', 'east', 'west') { Build-WallTerminalVariant $d }
Build-FloorAnchor
Build-ArrayCore
foreach ($d in 'north', 'south', 'east', 'west') { Build-FoldUnitVariant $d }
Build-MechModBay
Build-DecoyCore
Build-PhaseMatrix
Build-GravWall
Build-GravPort
Build-AmmoPylon
Build-BlackboxPod
Build-Singularity
foreach ($d in 'north', 'south', 'east', 'west') { Build-SupplyCrateVariant $d }
Build-PodLoader
Build-UIIcons

$count = @(Get-ChildItem (Join-Path $root 'Textures\StorageMechanism') -Recurse -Filter '*.png').Count
Write-Host "TEXTURES OK: generated DMS textures + _light.png overlays (total files: $count)"
