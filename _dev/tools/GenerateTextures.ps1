# Run with Windows PowerShell 5.1. Original vector sprites in 256-unit design space.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$repoRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$root = Join-Path $repoRoot 'Textures\StorageMechanism'
$source = @'
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public sealed class SMFoundry {
    readonly string root;
    Bitmap body, lamp;
    Graphics g, l;
    // Field enamel, graphite chassis and ceramic command equipment.
    const int Ink=0x101012, Void=0x1d1e20, Dark=0x333438, Iron=0x515255,
        Steel=0x777779, Grey=0xa1a0a0, Pale=0xc9c8c6, White=0xf7f7f5,
        Olive=0x545e51, Moss=0x394137, Sand=0xbd9539, Yellow=0xe5b64a,
        Red=0xbf3736, Lens=0x582b2c;
    public SMFoundry(string path) { root=path; }
    static Color C(int rgb,int alpha=255) { return Color.FromArgb(alpha,Color.FromArgb(rgb)); }
    static int Tone(int rgb,int n) {
        var c=C(rgb);
        return Color.FromArgb(Math.Max(0,Math.Min(255,c.R+n)),Math.Max(0,Math.Min(255,c.G+n)),Math.Max(0,Math.Min(255,c.B+n))).ToArgb();
    }
    static Graphics Canvas(Bitmap b) {
        var a=Graphics.FromImage(b);
        a.SmoothingMode=SmoothingMode.AntiAlias;
        a.InterpolationMode=InterpolationMode.HighQualityBicubic;
        a.PixelOffsetMode=PixelOffsetMode.HighQuality;
        return a;
    }
    void Start(int w=256,int h=256,int scale=4) {
        body=new Bitmap(w*scale,h*scale); lamp=new Bitmap(body.Width,body.Height);
        g=Canvas(body); l=Canvas(lamp); g.ScaleTransform(scale,scale); l.ScaleTransform(scale,scale);
    }
    void Save(Bitmap b,string name,int w,int h,bool icon=false) {
        SaveIn(b,icon?"UI":"Buildings",name,w,h);
    }
    void SaveIn(Bitmap b,string folder,string name,int w,int h) {
        string path=Path.Combine(root,folder,name+".png");
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            using(var dest=new Bitmap(w,h)) {
                using(var ctx=Canvas(dest))
                using(var attr=new ImageAttributes()) {
                    attr.SetWrapMode(WrapMode.TileFlipXY);
                    ctx.DrawImage(b,new Rectangle(0,0,w,h),0,0,b.Width,b.Height,GraphicsUnit.Pixel,attr);
                }
                dest.Save(tmp,ImageFormat.Png);
            }
            if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
        } finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    void Finish(string name,int size=256,bool rotate=false,bool tall=false,bool iconOnly=false) {
        g.Dispose(); l.Dispose();
        string key=iconOnly?name:"SM_"+name;
        using(var icon=new Bitmap(1024,1024)) {
            using(var a=Canvas(icon)) {
                if(tall) { a.TranslateTransform(512,512); a.RotateTransform(-26); a.ScaleTransform(.95f,.95f); a.TranslateTransform(-512,-512); }
                if(name=="WallTerminal") { a.TranslateTransform(-85,238); a.ScaleTransform(1.17f,1.35f); }
                var frame=new Rectangle(tall?241:0,0,tall?542:1024,1024);
                if(name=="GravWall") frame=new Rectangle(40,40,944,944);
                a.DrawImage(body,frame);
                // Show red pilot lights on the static icon only. Runtime masks stay neutral.
                using(var tint=new ImageAttributes()) {
                    tint.SetColorMatrix(new ColorMatrix { Matrix11=.36f, Matrix22=.31f });
                    a.DrawImage(lamp,frame,0,0,lamp.Width,lamp.Height,GraphicsUnit.Pixel,tint);
                }
            }
            Save(icon,key,128,128,true);
        }
        if(!iconOnly && name!="GravWall") {
            string[] suffixes = !rotate ? new[]{""}
                : (name=="WallTerminal" ? new[]{"_north","_west","_south","_east"} : new[]{"_south","_east","_north","_west"});
            foreach(string suffix in suffixes) {
                int w=tall?288:size,h=tall?544:size;
                if(tall && body.Width>body.Height) { w=544; h=288; }
                Save(body,key+suffix,w,h); Save(lamp,key+suffix+"_light",w,h);
                if(rotate) { body.RotateFlip(RotateFlipType.Rotate270FlipNone); lamp.RotateFlip(RotateFlipType.Rotate270FlipNone); }
            }
        }
        if(name=="GravWall") Save(lamp,key+"_light",256,256);
        body.Dispose(); lamp.Dispose();
    }
    void Bar(float x,float y,float w,float h,int col,int alpha=255) {
        using(var b=new SolidBrush(C(col,alpha))) g.FillRectangle(b,x,y,w,h);
    }
    void Line(float x,float y,float u,float v,int col,float width=2,int alpha=255) {
        using(var p=new Pen(C(col,alpha),width)) g.DrawLine(p,x,y,u,v);
    }
    void Disk(int x,int y,int r,int col) {
        using(var b=new SolidBrush(C(col))) g.FillEllipse(b,x-r,y-r,2*r,2*r);
    }
    void Arc(int x,int y,int r,int width,int start,int len,int col,Graphics ctx=null,int alpha=255) {
        using(var p=new Pen(C(col,alpha),width)) (ctx??g).DrawArc(p,x-r,y-r,2*r,2*r,start,len);
    }
    void Poly(int col,params int[] xy) {
        var p=new Point[xy.Length/2];
        for(int i=0;i<p.Length;i++) p[i]=new Point(xy[2*i],xy[2*i+1]);
        using(var b=new SolidBrush(C(col))) g.FillPolygon(b,p);
    }
    void Turn(float a) {
        foreach(var ctx in new[]{g,l}) { ctx.TranslateTransform(128,128); ctx.RotateTransform(a); ctx.TranslateTransform(-128,-128); }
    }
    void Cut(int x,int y,int w,int h,int d,int col) {
        int r=x+w,b=y+h;
        d=Math.Min(d,Math.Min(w,h)/2);
        Poly(col,x+d,y,r-d,y,r,y+d,r,b-d,r-d,b,x+d,b,x,b-d,x,y+d);
    }
    // Flat roof with a stepped, foreshortened south face.
    void Case(int x,int y,int w,int h,int d,int depth,int col,int edge=4) {
        int b=y+h,r=x+w;
        Cut(x-edge,y-edge,w+2*edge,h+2*edge+depth,d+edge/2,Ink);
        Cut(x,y,w,h+depth,d,Tone(col,-53));
        Poly(Tone(col,-85),x,b-d,x+d,b,x+d,b+depth,x,b+depth-d);
        Poly(Tone(col,-74),r,b-d,r-d,b,r-d,b+depth,r,b+depth-d);
        Cut(x,y,w,h,d,col);
        Bar(x+d,y,w-2*d,2,0xffffff,38);
        Bar(x+d,b,w-2*d,2,Ink,42);
    }
    void Bolt(int x,int y,int col=Dark) { Disk(x,y,3,col); }
    void Grille(int x,int y,int w,int n,int col=Void) {
        for(int i=0;i<n;i++) Bar(x,y+i*8,w,4,col);
    }
    void Tag(int x,int y,int col) {
        Bar(x,y,5,5,col); Bar(x+8,y,17,5,col); Bar(x+28,y,4,5,col); Bar(x+35,y,6,5,col);
    }
    void Mark(int x,int y,int col) {
        for(int i=0;i<3;i++) {
            int a=x+10*i;
            Poly(col,a,y+14,a+7,y,a+14,y,a+7,y+14);
        }
    }
    void Hazard(int x,int y,int w) {
        Bar(x,y,w,9,Dark);
        for(int i=0;i<=w-12;i+=13) Poly(Yellow,x+i,y+9,x+i+6,y,x+i+12,y,x+i+6,y+9);
    }
    void Led(int x,int y,int w,int h) {
        Bar(x-4,y-4,w+8,h+8,Ink); Bar(x-2,y-2,w+4,h+4,0x331e21);
        Bar(x,y,w,h,Lens);
        for(int i=3;i>=0;i--) using(var b=new SolidBrush(C(0xffffff,i==0?255:27)))
            l.FillRectangle(b,x-2*i,y-2*i,w+4*i,h+4*i);
    }
    void Ring(int x,int y,int r,int count,int margin=5) {
        int step=360/count;
        for(int a=0;a<360;a+=step) {
            Arc(x,y,r,10,a+margin,step-2*margin,Ink);
            Arc(x,y,r,5,a+margin,step-2*margin,Lens);
            Arc(x,y,r,14,a+margin,step-2*margin,0xffffff,l,45);
            Arc(x,y,r,5,a+margin,step-2*margin,0xffffff,l);
        }
    }
    void Pipe(int x,int y,int dx,int dy) {
        int end=x+dx,knee=y+dy-Math.Abs(dx);
        for(int j=0;j<2;j++) {
            int c=j==0?Void:Steel,w=j==0?10:6;
            Line(x,y,x,knee,c,w); Line(x,knee,end,y+dy,c,w);
            Disk(x,knee,w/2,c); Disk(end,y+dy,w/2,c);
            Line(end,y+dy,end,y+dy+14,c,w);
        }
    }
    void Bed() {
        Case(14,26,228,198,18,18,Iron,6);
        Cut(27,34,202,179,24,Void);
        for(int i=0;i<5;i++) Bar(41+36*i,230,29,7,Ink);
        foreach(int x in new[]{20,236}) foreach(int y in new[]{50,201}) Bolt(x,y);
        foreach(int x in new[]{17,215}) {
            Bar(x,79,24,98,Dark);
            for(int i=0;i<3;i++) Bar(x,90+i*33,24,9,Steel);
        }
    }
    void Cores() {
        Start(); Bed();
        Case(35,14,186,164,18,31,Olive,5);
        Mark(58,26,Pale); Tag(156,32,Moss);
        for(int j=0;j<3;j++) {
            int y=51+j*40;
            Cut(47,y,116,35,5,Moss); Bar(51,y+3,108,25,Iron);
            Bar(61,y+12,78,10,Ink); Bar(67,y+13,66,3,Steel);
            Bar(145,y+7,8,14,j==0?Yellow:Pale);
        }
        Bar(170,51,39,115,Moss); Grille(177,58,25,7,Void);
        Bar(177,127,25,28,Steel); Led(185,132,9,17);
        Grille(57,185,56,2); Tag(155,192,Steel);
        Finish("ProtoCore",512);

        Start(); Bed();
        for(int j=0;j<3;j++) Pipe(119+9*j,169,12,35);
        foreach(int x in new[]{23,137}) {
            Case(x,17,96,153,13,31,Pale,5);
            Bar(x+12,32,72,122,Iron);
            for(int i=0;i<4;i++) {
                int y=34+i*30;
                Bar(x+12,y,72,24,White); Bar(x+19,y+6,31,4,Grey);
                Bar(x+63,y+5,13,13,Dark); Bar(x+67,y+8,5,7,Steel);
            }
            Grille(x+16,177,35,2,Dark); Led(x+65,180,13,6);
        }
        Bar(119,40,18,118,Dark); Grille(122,48,12,13,Ink);
        Finish("ArrayCore",512);

        Start(); Bed();
        for(int j=0;j<3;j++) Pipe(92+11*j,186,-12,23);
        Case(34,12,188,155,24,35,White,5);
        Mark(64,24,Pale); Bar(115,30,73,5,Pale);
        for(int j=0;j<3;j++) for(int i=0;i<3;i++) {
            int x=56+i*49,y=48+35*j;
            Cut(x,y,46,31,5,Pale); Cut(x+3,y+2,40,27,4,Iron);
            Bar(x+9,y+7,28,17,Dark); Bar(x+12,y+10,22,3,Steel);
            if(j==1 && i==1) Led(x+15,y+13,16,5);
        }
        Tag(62,184,Grey); Grille(158,175,32,3); Led(127,175,6,19);
        Finish("PhaseMatrix",512);

        Start(); Bed();
        Disk(128,128,111,Ink); Disk(128,128,104,Steel);
        Disk(128,128,95,Dark);
        for(int i=0;i<4;i++) {
            Arc(128,128,87,27,235,70,Iron); Arc(128,128,96,4,238,64,Grey);
            Case(92,10,72,49,10,7,Pale);
            Grille(108,21,40,3,Iron); Bar(117,48,22,8,Sand);
            Turn(90);
        }
        Disk(128,128,69,Ink); Ring(128,128,61,4);
        for(int i=0;i<8;i++) {
            Poly(Iron,91,92,124,77,144,79,113,103,98,128);
            Line(96,99,136,81,Steel,3); Turn(45);
        }
        Disk(128,128,28,Ink);
        Finish("Singularity",512);

        Start(); Bed();
        for(int i=0;i<4;i++) {
            Poly(Ink,40,55,85,10,171,10,216,55,164,108,92,108);
            Poly(White,48,55,88,15,168,15,208,55,187,76,128,33,69,76);
            Poly(Pale,48,55,69,76,77,69,55,48);
            Grille(78,37,21,2); Bolt(170,32,Grey);
            Poly(Iron,77,79,128,41,179,79,168,90,128,57,88,90);
            Led(117,19,22,5); Turn(90);
        }
        Turn(45); Cut(76,76,104,104,9,Ink); Cut(83,83,90,90,7,Steel);
        Cut(87,87,82,82,5,Void); Turn(-45);
        Ring(128,128,34,4); Disk(128,128,27,Ink);
        Finish("HorizonCore",512);

        Start();
        Disk(128,128,119,Ink); Disk(128,128,113,Iron);
        for(int i=0;i<6;i++) {
            Arc(128,128,95,30,243,54,Dark);
            Arc(128,128,103,5,244,51,Grey);
            Poly(Ink,68,43,91,8,165,8,185,43,158,81,108,81);
            Poly(White,75,42,94,13,162,13,178,42,156,72,111,72);
            Poly(Pale,75,42,99,42,124,72,111,72);
            Poly(Pale,156,72,178,42,172,33,143,72);
            Bar(111,23,34,4,Grey); Led(119,53,24,5);
            Turn(60);
        }
        Disk(128,128,60,Ink); Ring(128,128,51,6);
        Poly(White,128,90,161,109,128,128,95,109);
        Poly(Pale,95,113,126,131,126,166,95,148);
        Poly(Grey,161,113,130,131,130,166,161,148);
        Finish("EternityCore",512);
    }
    void LongUnits() {
        Start(144,272);
        Case(12,12,120,227,11,20,Olive,6);
        Mark(29,23,Pale); Tag(79,30,Moss);
        for(int j=0;j<5;j++) {
            int y=46+36*j;
            Bar(18,y,108,32,Moss); Bar(25,y+4,94,23,Void);
            for(int i=0;i<4;i++) {
                int x=29+17*i;
                Bar(x,y+5,14,20,Steel); Bar(x+3,y+7,8,5,i==0?Sand:Pale);
                Bar(x+3,y+20,8,4,Iron);
            }
            Led(103,y+12,9,6);
        }
        Bar(41,243,62,10,Void);
        Finish("FieldRack",256,true,true);

        Start(144,272);
        Case(13,12,118,227,12,20,Iron,6);
        for(int j=0;j<2;j++) {
            int y=70+109*j;
            Case(19,y-52,106,97,15,6,Pale);
            Disk(72,y,41,Iron); Disk(72,y,36,Void); Ring(72,y,30,4);
            Disk(72,y,21,Steel); Disk(72,y,12,Dark);
            Bar(42,y+39,60,4,Grey);
        }
        Bar(7,115,130,16,Dark); Bar(10,117,124,8,Steel);
        Grille(44,244,56,2,Ink);
        Finish("FoldUnit",256,true,true);

        Start(144,272);
        Case(11,13,122,222,16,23,Olive,6);
        Bar(23,29,98,189,Moss);
        for(int j=0;j<7;j++) Bar(28,38+25*j,88,17,Olive);
        foreach(int y in new[]{45,178}) {
            Bar(7,y,130,23,Ink); Bar(9,y+2,126,16,Steel);
            Case(46,y-5,52,27,4,4,Sand,3); Bar(56,y+3,32,9,Dark);
        }
        Cut(38,82,68,81,10,Moss); Cut(43,86,58,72,8,Pale);
        // Air-drop canopy and cargo.
        Poly(Moss,49,115,54,102,66,95,78,95,90,102,95,115);
        Line(53,117,65,135,Moss,4); Line(91,117,79,135,Moss,4); Bar(70,117,4,16,Moss);
        Bar(61,132,22,17,Moss); Led(57,216,30,6);
        Tag(51,244,Iron);
        Finish("SupplyCrate",256,true,true);
    }
    void Monitor(int y) {
        Case(28,y,200,73,12,18,Pale,6);
        Cut(41,y+9,121,55,6,Dark); Bar(48,y+15,107,43,Void);
        for(int i=0;i<3;i++) {
            Bar(55,y+22+11*i,6,5,Red);
            Bar(66,y+22+11*i,36+13*((i+1)%3),5,Pale);
        }
        Bar(144,y+19,4,34,Iron); Bar(144,y+19,4,14,White);
        Grille(175,y+14,37,3,Iron); Led(178,y+47,19,7);
        Bolt(211,y+50,Iron); Bar(49,y+79,109,5,Steel);
    }
    void Access() {
        Start();
        Case(50,77,156,135,21,18,Iron,7);
        Case(35,117,186,73,9,19,Steel,5);
        Bar(46,128,116,51,Dark);
        for(int i=0;i<9;i++) for(int j=0;j<3;j++)
            Bar(51+i*12,133+j*12,9,9,(i==8 && j==2)?Sand:Grey);
        Bar(79,169,54,6,Grey); Cut(171,128,39,51,5,Iron);
        Bar(179,140,23,29,Void); Bar(184,146,13,5,Red);
        Monitor(24); Finish("Terminal",288,true);
        Start(); Monitor(10); Finish("WallTerminal",256,true);

        Start();
        Disk(128,128,108,Ink); Disk(128,128,101,Iron);
        for(int j=0;j<4;j++) {
            Arc(128,128,85,23,232,76,Steel);
            Arc(128,128,95,3,234,72,Grey);
            Cut(105,22,46,49,6,Dark); Bar(113,28,30,12,Sand); Led(117,49,22,6);
            Bolt(78,57); Turn(90);
        }
        Disk(128,128,65,Void); Disk(128,128,56,Steel);
        Bar(88,108,80,40,Dark); Grille(94,114,68,4,Ink);
        Finish("FloorAnchor");

        Start();
        Case(17,18,222,203,20,16,Iron,7);
        Cut(31,32,194,173,9,Sand); Bar(44,46,168,145,Dark);
        Poly(Void,44,46,212,46,187,77,69,77); Bar(69,77,118,89,Ink);
        for(int i=0;i<7;i++) Bar(73+16*i,80,13,82,Dark);
        for(int i=0;i<2;i++) {
            int y=88+34*i;
            Poly(Yellow,91,y,128,y+16,165,y,165,y+12,128,y+29,91,y+12);
        }
        Hazard(76,193,104); Led(26,93,7,43); Led(223,93,7,43);
        foreach(int x in new[]{27,210}) foreach(int y in new[]{26,194}) Bar(x,y,19,19,Steel);
        Finish("Hopper",288);

        // SM_CraftTerminal: compact 1x1 robotic fabrication pedestal with dual articulated arms reaching South toward the workbench.
        Start();
        const int CraftCyan = 0x38e8d4, CraftTeal = 0x124452;
        Case(42,26,172,146,18,16,Iron,6);
        Cut(56,38,144,120,10,Dark);
        // Core void-link rotor disc
        Disk(128,96,44,Ink); Disk(128,96,38,CraftTeal);
        Arc(128,96,29,6,210,120,CraftCyan); Arc(128,96,29,6,30,120,CraftCyan);
        Disk(128,96,15,Steel); Led(121,89,14,14);
        // Side safety rails
        Bar(50,52,10,90,Sand); Bar(196,52,10,90,Sand);
        // Dual articulated robotic manipulator arms reaching South (y=158..244)
        foreach(int sx in new[]{68,164}) {
            Bar(sx-4,154,32,64,Ink);
            Bar(sx,158,24,56,Steel);
            Bar(sx+6,162,12,48,Grey);
            Disk(sx+12,164,12,Ink); Disk(sx+12,164,8,Yellow);
            // Precision gripper claw facing South
            Poly(Ink, sx-2,214, sx+26,214, sx+30,242, sx+18,246, sx+12,230, sx+6,246, sx-6,242);
            Poly(Pale, sx+2,218, sx+22,218, sx+25,239, sx+17,241, sx+12,226, sx+7,241, sx-1,239);
        }
        // Center precision laser/void emitter nozzle reaching South
        Bar(114,162,28,54,Ink); Bar(118,166,20,46,Void);
        Led(122,194,12,20);
        Finish("CraftTerminal",256,true);
    }
    void WallTile(int mask) {
        Bar(10,10,236,236,Ink); Bar(16,16,224,224,Iron);
        for(int i=0;i<4;i++) {
            if((mask&(1<<i))!=0) {
                Bar(10,0,236,58,Ink); Bar(16,0,224,58,Iron);
                Bar(69,0,118,61,Dark);
                foreach(int x in new[]{81,119,157}) {
                    Bar(x,0,18,61,Void); Bar(x+1,0,10,61,Steel);
                }
            } else {
                Bar(33,16,190,26,Dark); Bar(38,16,180,16,Steel);
                Bar(94,21,68,5,Grey);
            }
            Turn(90);
        }
        Case(41,42,174,146,23,28,Pale,5);
        Bar(56,75,144,86,Grey); Bar(56,77,144,81,Pale);
        Mark(68,88,Grey); Grille(146,89,38,3,Iron);
        Bar(86,122,84,22,Dark); Bar(94,125,68,16,Ink); Bar(98,129,60,8,Lens);
        Tag(71,200,Steel); Grille(149,195,38,2);
    }
    void Bulkhead() {
        Start(1024,1024,2);
        for(int mask=0;mask<16;mask++) {
            var state=g.Save(); g.TranslateTransform(256*(mask%4),256*(3-mask/4));
            WallTile(mask); g.Restore(state);
        }
        g.Dispose(); l.Dispose(); Save(body,"SM_GravWall_Atlas",1024,1024); body.Dispose(); lamp.Dispose();
        Start(); WallTile(10); Led(98,129,60,8); Finish("GravWall");

        Start();
        Case(9,39,238,159,18,25,Iron,6);
        Case(53,29,150,157,15,25,Pale);
        Bar(65,57,126,108,Dark); Bar(72,63,112,91,Ink);
        for(int i=0;i<5;i++) Bar(76,66+i*17,104,12,Iron);
        Bar(73,126,110,28,Void); Bar(84,134,88,8,Steel);
        Hazard(76,166,104);
        foreach(int x in new[]{17,202}) {
            Case(x,26,37,182,6,16,Steel);
            Grille(x+7,43,23,5); Grille(x+7,156,23,5);
            Led(x+14,98,9,39);
        }
        Finish("GravPort");
    }
    void CraftServer() {
        const string CraftServer = "CraftServer";
        const int Cyan=0x38e8d4, Glass=0x124452;
        Start();
        Case(12,16,232,202,18,20,Iron,6);
        Cut(21,24,214,187,14,Void);
        Bar(89,29,78,177,Dark);
        foreach(int x in new[]{101,149}) {
            Bar(x,30,6,174,Ink);
            Bar(x+1,30,2,174,Steel);
        }
        foreach(int y in new[]{32,183}) {
            Cut(93,y,70,19,5,Iron);
            Grille(99,y+4,58,2);
        }

        // Four removable blade magazines with recessed intake fins.
        foreach(int x in new[]{22,170}) foreach(int y in new[]{28,122}) {
            Case(x,y,64,82,8,4,Steel,3);
            Cut(x+6,y+9,52,61,4,Ink);
            for(int i=0;i<5;i++) {
                int row=y+11+i*12;
                Bar(x+8,row,48,10,Dark);
                Bar(x+8,row,48,2,Grey);
                Bar(x+10,row+3,28,6,Void);
                for(int fin=0;fin<7;fin++)
                    Bar(x+11+fin*4,row+3,2,6,Iron);
                Bar(x+41,row+3,5,6,Ink);
                Bar(x+49,row+4,5,3,i==0?Yellow:Cyan);
            }
            Bar(x+17,y+3,30,4,Pale);
            Bar(x+17,y+74,30,5,Dark);
            Bar(x+20,y+74,24,2,Grey);
            foreach(int bx in new[]{x+9,x+55}) foreach(int by in new[]{y+5,y+76}) {
                Bolt(bx,by,Ink);
                Bar(bx-2,by-1,4,1,Grey);
            }
        }

        // Armored octagonal socket and suspended processor die.
        Case(81,69,94,94,27,5,Iron,4);
        Cut(83,71,90,90,26,Steel);
        Cut(85,73,86,86,25,Ink);
        Cut(86,74,84,84,24,Glass);
        Ring(128,116,36,8,4);
        for(int angle=0;angle<360;angle+=45)
            Arc(128,116,36,5,angle+4,37,Cyan);
        Arc(128,116,26,2,0,360,Cyan);
        Arc(128,116,26,8,0,360,0xffffff,l,48);
        Arc(128,116,26,2,0,360,0xffffff,l);
        foreach(int x in new[]{107,143}) foreach(int y in new[]{95,131}) {
            Led(x,y,6,6);
            Bar(x,y,6,6,Cyan);
        }
        Cut(112,100,32,32,6,Ink);
        Cut(115,103,26,26,5,Cyan);
        Cut(117,105,22,22,4,Glass);
        for(int i=0;i<4;i++) for(int j=0;j<4;j++)
            Bar(119+i*5,107+j*5,3,3,Cyan);
        foreach(int x in new[]{99,157}) foreach(int y in new[]{87,145})
            Disk(x,y,2,Ink);

        Cut(31,214,194,23,6,Ink);
        Hazard(38,221,40);
        Hazard(178,221,40);
        for(int x=83;x<173;x+=6) {
            Bar(x,218,4,15,Dark);
            Bar(x,218,2,15,Steel);
        }
        Finish(CraftServer, 512);
    }
    void Special() {
        CraftServer();

        // SM_NutrientSynthesizer: 1x1 compact cryo-food synthesis pod with glowing mint-cyan chamber & dispensing slot.
        Start();
        const int SynIce = 0x154b5c, SynCyan = 0x38e4ec, SynMint = 0x8efaf2, SynWhite = 0xe8ffff;
        Case(22,18,212,196,24,26,Pale,7);
        Cut(42,36,172,126,18,Dark);
        Cut(48,42,160,114,14,SynIce);
        Cut(78,48,100,102,16,Ink);
        Cut(82,52,92,94,14,SynCyan);
        Cut(90,60,76,78,10,SynMint);
        Bar(98,68,20,58,SynWhite,180);
        Bar(132,76,18,44,SynCyan,210);
        Bar(54,56,16,84,Steel); Bar(186,56,16,84,Steel);
        Grille(56,64,12,8,Dark); Grille(188,64,12,8,Dark);
        Bar(74,174,108,24,Ink); Bar(78,178,100,16,Void);
        Bar(86,182,84,8,SynCyan);
        Led(56,176,12,12); Led(188,176,12,12);
        using(var lb=new SolidBrush(C(0xffffff,210))) l.FillRectangle(lb,94,64,68,70);
        Bolt(34,30); Bolt(222,30); Bolt(34,200); Bolt(222,200);
        Finish("NutrientSynthesizer",256);
        Start();
        Case(43,22,170,191,36,23,Iron,7);
        Case(57,13,142,178,30,25,Sand,5);
        Cut(75,31,106,140,21,Dark); Cut(81,39,94,120,19,Void);
        for(int i=0;i<4;i++) Bar(93,54+11*i,70,4,Iron);
        Bar(98,105,60,34,Dark); Led(107,116,42,9);
        foreach(int x in new[]{34,181}) {
            Case(x,65,41,105,9,16,Steel);
            Bolt(x+20,79); Bolt(x+20,155); Bar(x+12,96,17,43,Iron);
        }
        Tag(107,199,Dark); Finish("BlackboxPod");

        Start();
        Case(35,25,186,182,22,29,Iron,6);
        foreach(int x in new[]{16,188}) {
            Case(x,48,52,139,12,21,Olive,6);
            Grille(x+10,66,32,6); Mark(x+9,147,Moss);
        }
        Case(66,15,124,179,13,25,Olive,5);
        Bar(77,43,102,134,Moss); Bar(81,47,94,126,Void);
        for(int i=0;i<3;i++) {
            int x=88+28*i;
            Poly(Sand,x,85,x+7,62,x+10,57,x+13,62,x+20,85,x+20,144,x,144);
            Bar(x+4,84,5,58,Yellow); Bar(x,98,20,6,0x805f2c);
            Bar(x,148,20,9,Sand);
        }
        Led(105,199,46,7); Finish("AmmoPylon");

        Start(); Bed();
        Case(44,41,168,130,12,32,Olive,5);
        foreach(int x in new[]{60,196}) {
            Bar(x-8,34,16,71,Moss); Bar(x-5,6,10,88,Ink); Bar(x-3,8,6,77,Grey);
            Bar(x-3,19,6,6,Iron); Bar(x-3,31,6,6,Iron);
        }
        Disk(128,108,59,Moss); Disk(128,108,54,Dark);
        Arc(128,108,44,5,205,130,Grey); Arc(128,108,31,5,203,134,Pale);
        Arc(128,108,44,5,25,130,Grey); Arc(128,108,31,5,23,134,Pale);
        Disk(128,108,18,Ink); Led(119,99,18,18);
        Grille(62,178,52,3); Tag(149,187,Iron);
        Finish("DecoyCore",512);

        Start();
        Case(16,28,224,194,16,16,Iron,6);
        Cut(41,31,174,183,12,Void);
        for(int j=0;j<11;j++) Bar(55,46+j*15,146,9,Dark);
        Disk(128,128,67,Ink); Disk(128,128,61,Steel); Disk(128,128,53,Dark);
        Ring(128,128,44,2,54);
        // Empty docking pad with two articulated clamping jaws.
        foreach(int x in new[]{13,191}) {
            Case(x,35,52,149,8,33,Sand,5); Grille(x+10,47,32,4,Iron);
            Bar(x+14,83,24,88,Dark); Bar(x+21,84,10,85,Grey);
            Bar(x+11,193,30,12,Dark);
        }
        for(int i=0;i<2;i++) {
            Bar(25,111,75,34,Ink); Bar(39,117,51,21,Steel);
            Disk(39,128,21,Void); Disk(39,128,16,Grey); Disk(39,128,8,Dark);
            Cut(77,95,23,66,6,Ink); Bar(81,101,13,54,Yellow);
            Turn(180);
        }
        Case(73,11,110,40,6,10,Steel); Mark(85,24,Pale); Led(144,26,22,6);
        Hazard(76,204,104); Finish("MechModBay",512);

        Start();
        Case(25,41,206,162,16,25,Iron,6);
        Bar(67,45,122,150,Void);
        for(int j=0;j<6;j++) Bar(73,53+j*23,110,14,Dark);
        foreach(int x in new[]{28,180}) {
            Case(x,15,48,185,9,21,Sand,5);
            Bar(x+9,32,30,148,Dark); Bar(x+16,38,16,136,Steel);
            Bar(x+16,38,5,136,Grey);
            Case(x-3,128,54,43,6,9,Iron); Led(x+12,144,24,8);
        }
        Poly(White,128,62,166,107,141,107,141,157,115,157,115,107,90,107);
        Hazard(82,191,91); Finish("PodLoader");
    }
    void Commands() {
        Start(); Case(20,26,216,181,20,23,Pale,7);
        for(int i=0;i<3;i++) {
            int y=46+i*48;
            Bar(39,y,178,42,Dark); Bar(44,y+4,168,30,Iron);
            Bar(58,y+13,86,12,Void); Bar(62,y+13,78,4,Grey);
            Led(174,y+13,20,9);
        }
        Finish("VaultInventory",128,false,false,true);

        Start();
        foreach(int x in new[]{12,154}) {
            Case(x,40,90,148,13,24,x<100?Steel:Olive,7);
            Grille(x+14,57,62,3); Tag(x+24,171,Dark);
        }
        Poly(Ink,28,97,135,97,135,61,226,127,135,193,135,157,28,157);
        Poly(Yellow,38,107,145,107,145,81,209,127,145,173,145,147,38,147);
        Finish("MigrateVoidVault",128,false,false,true);

        // SM_VoidSweep: unmistakable cyan drag-selection box + void vortex + inward arrows.
        Start();
        const int DeepTeal = 0x0d2630, MidCyan = 0x169cb5, BrightCyan = 0x38f0dc, IceCyan = 0xb8fff6;
        // Soft subtle dark-teal selection fill inside the drag box
        Bar(22,22,212,212,DeepTeal,110);
        // 4 bold corner drag-box brackets with dark ink border
        for(int i=0;i<4;i++) {
            // Top-left bracket: (14,14) leg 54, thickness 14
            Bar(10,10,62,22,Ink); Bar(10,10,22,62,Ink);
            Bar(14,14,54,14,BrightCyan); Bar(14,14,14,54,BrightCyan);
            Turn(90);
        }
        // Center void vortex portal
        Disk(128,128,60,Ink);
        Disk(128,128,54,DeepTeal);
        Arc(128,128,42,8,20,115,MidCyan);
        Arc(128,128,42,8,200,115,BrightCyan);
        Arc(128,128,28,6,110,100,BrightCyan);
        Arc(128,128,28,6,290,100,IceCyan);
        Disk(128,128,14,IceCyan);
        // 4 inward-pointing diagonal arrows from corners toward center vortex
        for(int i=0;i<4;i++) {
            // Top-left arrow pointing toward (92,92)
            Poly(Ink, 34,47, 47,34, 79,66, 92,53, 98,98, 53,92, 66,79);
            Poly(IceCyan, 40,47, 47,40, 77,70, 86,61, 91,91, 61,86, 70,77);
            Turn(90);
        }
        Finish("SM_VoidSweep",128,false,false,true);
    }
    void Items() {
        // Preserve user's custom SM_IceboxNutrientPaste.png if already present on disk!
        string pastePath = Path.Combine(root,"Items","SM_IceboxNutrientPaste.png");
        if (File.Exists(pastePath)) return;
        // SM_IceboxNutrientPaste: sleek frosted cryo-ration tray with chilled cyan-mint paste & icebox seal.
        Start();
        const int DeepIce = 0x164a5b, FrostCyan = 0x3ad4e6, MintGel = 0x7ef3ef, IceWhite = 0xe8ffff, TrayRim = 0xd8dcde;
        // Ground shadow
        Cut(30,174,196,42,14,Ink);
        // Industrial ceramic/steel stepped ration tray
        Case(26,56,204,132,18,22,TrayRim,7);
        // Inner recessed well
        Cut(42,72,172,100,12,Dark);
        Cut(46,76,164,92,10,DeepIce);
        // Main frosted cyan-mint nutrient gel compartment (left/center)
        Cut(52,82,112,80,10,FrostCyan);
        Cut(58,88,100,68,8,MintGel);
        // Creamy swirled highlight & chilled sheen across the gel
        Poly(IceWhite, 68,102, 134,94, 146,104, 118,116, 74,114);
        Poly(FrostCyan, 74,126, 138,118, 144,132, 82,142);
        Poly(IceWhite, 86,144, 132,138, 128,148, 88,150);
        // Right side cryo-condenser & flavor capsule bay
        Cut(170,82,34,42,5,Steel);
        Cut(174,86,26,34,4,Pale);
        // Tiny frosted icebox cube emblem on capsule
        Cut(180,94,14,14,3,FrostCyan);
        Bar(183,97,5,5,IceWhite);
        // Lower-right condiment / vitamin micro-pod
        Cut(170,130,34,32,5,Steel);
        Disk(187,146,10,DeepIce);
        Disk(187,146,7,Yellow);
        Disk(185,144,2,White);
        // Tray corner bolts & front status tag
        Bolt(36,66,Steel); Bolt(220,66,Steel);
        Bolt(36,178,Steel); Bolt(220,178,Steel);
        Bar(94,196,68,6,FrostCyan);
        Bar(100,198,28,2,IceWhite);
        g.Dispose(); l.Dispose();
        SaveIn(body,"Items","SM_IceboxNutrientPaste",128,128);
        body.Dispose(); lamp.Dispose();
    }
    public void Run() {
        Directory.CreateDirectory(Path.Combine(root,"UI"));
        Directory.CreateDirectory(Path.Combine(root,"Buildings"));
        Directory.CreateDirectory(Path.Combine(root,"Items"));
        Cores(); LongUnits(); Access(); Bulkhead(); Special(); Commands(); Items();
    }
}
'@
Add-Type -TypeDefinition $source -ReferencedAssemblies System.Drawing
[SMFoundry]::new($root).Run()
$buildings = @(Get-ChildItem (Join-Path $root 'Buildings') -Filter '*.png').Count
$icons = @(Get-ChildItem (Join-Path $root 'UI') -Filter '*.png').Count
Write-Host "Texture inventory: $buildings building textures and $icons icons."

