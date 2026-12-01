using System.Text;
using HisabPro.Core.Visualization;
using HisabPro.Desktop.Controls;
using HisabPro.Desktop.ViewModels;
using HisabPro.Infrastructure.Visualization;
using Xunit;

namespace HisabPro.Core.Tests;

public class RoomVisualizerTests
{
    private static SurfacePoint[] Box(double a, double b, double c, double d) => [new(a,b),new(c,b),new(c,d),new(a,d)];
    private static RoomSurface Surface() => new(Box(.1,.1,.9,.9), Box(.1,.1,.9,.9), [Box(.4,.4,.6,.6)]);
    private static RoomPixels Solid(int w, int h, byte r, byte g, byte b) => new(w,h,Enumerable.Range(0,w*h).SelectMany(_ => new byte[]{r,g,b,255}).ToArray());
    private static byte[] Pixel(RoomPixels p, int x, int y) => p.Rgba.AsSpan((y*p.Width+x)*4,4).ToArray();
    private static GalleryProduct Product(int id) => new() { Id=id, Name=$"Tile {id}", Sku=$"T-{id}", Category="Tiles", Unit="piece" };

    [Fact]
    public void PaintChangesOnlySurfaceAndPreservesFurnitureAndInput()
    {
        var room=Solid(100,100,120,120,120); var before=room.Rgba.ToArray();
        var result=RoomRenderer.Render(room,null,Surface(),new(true,200,40,30));
        Assert.Equal(new byte[]{200,40,30,255},Pixel(result,20,20));
        Assert.Equal(Pixel(room,0,0),Pixel(result,0,0));
        Assert.Equal(Pixel(room,50,50),Pixel(result,50,50));
        Assert.Equal(before,room.Rgba);
    }

    [Fact]
    public void TileRepeatUsesRealSwatchAndPerspectiveRatherThanStretchingThePhoto()
    {
        var texture=Solid(20,20,255,0,0);
        for(int y=0;y<20;y++) for(int x=10;x<20;x++) { var i=(y*20+x)*4;texture.Rgba[i]=0;texture.Rgba[i+2]=255; }
        var room=Solid(100,100,128,128,128);
        var surface=new RoomSurface(Box(0,0,1,1),Box(0,0,1,1),[]);
        var result=RoomRenderer.Render(room,texture,surface,new(false,0,0,0,2,2,0));
        Assert.Equal(new byte[]{255,0,0,255},Pixel(result,10,20));
        Assert.Equal(new byte[]{0,0,255,255},Pixel(result,35,20));
        Assert.Equal(Pixel(result,10,20),Pixel(result,60,20));
        var perspective=surface with {Plane=[new(.25,0),new(.75,0),new(1,1),new(0,1)]};
        var warped=RoomRenderer.Render(room,texture,perspective,new(false,0,0,0,2,2,0));
        Assert.NotEqual(Pixel(result,20,5),Pixel(warped,20,5));
    }

    [Fact]
    public void ShadowsAreRetainedAndInvalidGeometryOrCancellationCannotExport()
    {
        var room=Solid(100,100,160,160,160);
        for(int y=10;y<40;y++) for(int x=10;x<40;x++) for(int c=0;c<3;c++) room.Rgba[(y*100+x)*4+c]=60;
        var output=RoomRenderer.Render(room,null,Surface(),new(true,180,100,80));
        Assert.True(Pixel(output,20,20)[0]<Pixel(output,70,70)[0]);
        Assert.Throws<InvalidDataException>(()=> (Surface() with {Plane=[new(0,0),new(1,1),new(1,0),new(0,1)]}).Validate());
        Assert.Throws<InvalidDataException>(()=> (Surface() with {Outline=[new(double.NaN,0),new(1,0),new(0,1)]}).Validate());
        Assert.Throws<OperationCanceledException>(()=>RoomRenderer.Render(room,null,Surface(),new(true,1,2,3),new CancellationToken(true)));
    }

    [Fact]
    public void CodecNormalizesExifRotationAndRejectsUnsupportedOrHugeInput()
    {
        var raw=Solid(80,40,240,10,10);
        for(int y=20;y<40;y++) for(int x=0;x<80;x++) { int i=(y*80+x)*4;raw.Rgba[i]=10;raw.Rgba[i+2]=240; }
        var jpeg=RoomImageCodec.Encode(raw,false);
        byte[] exif=[0xff,0xe1,0,34,69,120,105,102,0,0,73,73,42,0,8,0,0,0,1,0,18,1,3,0,1,0,0,0,6,0,0,0,0,0,0,0];
        var oriented=RoomImageCodec.Decode([..jpeg[..2],..exif,..jpeg[2..]]);
        Assert.Equal(40,oriented.Pixels.Width); Assert.Equal(80,oriented.Pixels.Height);
        var left=Pixel(oriented.Pixels,5,20); var right=Pixel(oriented.Pixels,35,20);
        Assert.True(left[2]>left[0]+100); Assert.True(right[0]>right[2]+100);
        Assert.Equal(40,RoomImageCodec.Decode(oriented.Jpeg).Pixels.Width);
        Assert.Throws<InvalidDataException>(()=>RoomImageCodec.Decode(new byte[10*1024*1024+1]));
        Assert.Throws<InvalidDataException>(()=>RoomImageCodec.Decode(Encoding.UTF8.GetBytes("not a photo")));
    }

    [Fact]
    public async Task LateDetectionCannotApplyToAnotherSurfaceOrClosedWindow()
    {
        var fake=new Detector(); var product=Product(1);
        using var vm=new RoomVisualizerViewModel([product],product,_=>Task.FromResult<byte[]?>(null),fake);
        await vm.ImportRoomAsync(RoomImageCodec.Encode(Solid(64,64,128,128,128),false));
        Assert.False(vm.CanDetect);
        vm.HasConsent=true;
        var detect=vm.DetectAsync(); Assert.True(vm.IsBusy);
        vm.Target="Wall";
        fake.Result.SetResult(new(Surface(),.9,"Review edges."));
        await detect;
        Assert.Null(vm.Surface); Assert.Null(vm.PreviewPng); Assert.False(vm.IsBusy);
        vm.Dispose(); Assert.Null(vm.RoomPng);
    }

    [Fact]
    public async Task SwitchingProductsAndPaintReusesDetectionWithoutAnotherOnlineCall()
    {
        var fake=new Detector();var p=Product(1);var second=Product(2);
        var swatch=RoomImageCodec.Encode(Solid(64,64,190,150,90));
        using var vm=new RoomVisualizerViewModel([p,second],p,_=>Task.FromResult<byte[]?>(swatch),fake);
        await vm.LoadProductAsync(); await vm.ImportRoomAsync(RoomImageCodec.Encode(Solid(64,64,128,128,128),false));
        vm.HasConsent=true; fake.Result.SetResult(new(Surface(),.9,"Review edges.")); await vm.DetectAsync();
        await vm.RenderAsync(); Assert.True(vm.CanExport);
        vm.Material="Paint";vm.PaintHex="#336699";await vm.RenderAsync();
        Assert.Equal(1,fake.Calls);Assert.True(vm.CanExport);
        vm.PaintHex="bad";await vm.RenderAsync();Assert.False(vm.CanExport);Assert.Null(vm.PreviewPng);
        vm.PaintHex="#336699";vm.SelectedProduct=second;await vm.LoadProductAsync();await vm.RenderAsync();
        Assert.Equal(1,fake.Calls);Assert.True(vm.CanExport);
    }

    private sealed class Detector : IRoomDetectionClient
    {
        public int Calls; public TaskCompletionSource<RoomDetection> Result=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<RoomDetection> DetectAsync(byte[] jpeg,string target,CancellationToken cancellation) { Calls++; return Result.Task; }
    }
}
