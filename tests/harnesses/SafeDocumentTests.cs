using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RongView
{
    internal static class SafeDocumentTests
    {
        static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
        static BitmapDecoder Read(string p) { using(var s=File.OpenRead(p)) return BitmapDecoder.Create(s, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad); }
        static bool Save(string p,string target,double angle,bool export) { return ImageProcessingService.SaveDocumentAsync(p,target,angle,false,export,CancellationToken.None).GetAwaiter().GetResult(); }
        [STAThread]
        static int Main()
        {
            var root=Path.Combine(Path.GetTempPath(),"RongView-SafeSave-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
            try
            {
                var data=new byte[80*40*4]; for(int i=0;i<data.Length;i+=4) { data[i+2]=180; data[i+3]=255; }
                var bitmap=BitmapSource.Create(80,40,96,96,PixelFormats.Bgra32,null,data,320); bitmap.Freeze();
                foreach(var ext in new[]{"gif","tif"})
                {
                    var path=Path.Combine(root,"multi."+ext);
                    BitmapEncoder encoder=ext=="gif" ? (BitmapEncoder)new GifBitmapEncoder() : new TiffBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using(var stream=File.Create(path)) encoder.Save(stream);
                    var before=File.ReadAllBytes(path);
                    Assert(!Save(path,path,0,false),"Unchanged document must be a no-op");
                    Assert(before.SequenceEqual(File.ReadAllBytes(path)),"Unchanged multi-frame file changed");
                    var copy=Path.Combine(root,"copy."+ext); Save(path,copy,0,false);
                    Assert(before.SequenceEqual(File.ReadAllBytes(copy)) && Read(copy).Frames.Count==2,"Copy lost frames or metadata");
                    var rejected=false; try { Save(path,path,90,true); } catch(MultiFrameExportException) { rejected=true; }
                    Assert(rejected && before.SequenceEqual(File.ReadAllBytes(path)),"Edited multi-frame original was overwritten");
                    rejected=false; try { ImageProcessingService.SaveAsync(path,bitmap,null,95,CancellationToken.None).GetAwaiter().GetResult(); } catch(MultiFrameExportException) { rejected=true; }
                    Assert(rejected && before.SequenceEqual(File.ReadAllBytes(path)),"Generic writer bypassed multi-frame protection");
                    var export=Path.Combine(root,"export-"+ext+".png");
                    rejected=false; try { Save(path,export,90,false); } catch(MultiFrameExportException) { rejected=true; }
                    Assert(rejected && !File.Exists(export),"Partial export was not explicit");
                    Save(path,export,90,true); Assert(Read(export).Frames.Count==1 && Read(export).Frames[0].PixelWidth==40,"Explicit current-frame export failed");
                }
                var jpg=Path.Combine(root,"photo.jpg"); var meta=new BitmapMetadata("jpg");
                meta.CameraManufacturer="SafeCamera"; meta.SetQuery("/app1/ifd/{ushort=274}",(ushort)6);
                var jpeg=new JpegBitmapEncoder(); jpeg.Frames.Add(BitmapFrame.Create(bitmap,null,meta,null)); using(var stream=File.Create(jpg)) jpeg.Save(stream);
                var bytes=File.ReadAllBytes(jpg); var time=File.GetLastWriteTimeUtc(jpg);
                Assert(!Save(jpg,jpg,0,false) && bytes.SequenceEqual(File.ReadAllBytes(jpg)) && time==File.GetLastWriteTimeUtc(jpg),"No-op JPEG was rewritten");
                Save(jpg,jpg,90,false);
                var result=Read(jpg).Frames[0]; var afterMeta=(BitmapMetadata)result.Metadata;
                Assert(afterMeta.CameraManufacturer=="SafeCamera","Camera EXIF was lost");
                Assert(Convert.ToUInt16(afterMeta.GetQuery("/app1/ifd/{ushort=274}"))==1,"EXIF orientation was not normalized");
                Assert(result.PixelWidth==80 && result.PixelHeight==40,"EXIF and user rotation composed incorrectly");
                var target=Path.Combine(root,"atomic.bin"); File.WriteAllText(target,"ORIGINAL");
                var threw=false; try { ImageProcessingService.WriteAtomically(target,s=> {s.WriteByte(0);throw new IOException("injected");},CancellationToken.None); } catch(IOException) {threw=true;}
                Assert(threw && File.ReadAllText(target)=="ORIGINAL","Failed encoding damaged target");
                var cancel=new CancellationTokenSource();
                threw=false; try { ImageProcessingService.WriteAtomically(target,s=> {s.WriteByte(0);cancel.Cancel();},cancel.Token); } catch(OperationCanceledException) {threw=true;}
                Assert(threw && File.ReadAllText(target)=="ORIGINAL","Cancelled save damaged target");
                threw=false; try { ImageProcessingService.WriteAtomically(target,s=> {s.WriteByte(0);File.WriteAllText(target,"EXTERNAL CHANGE");},CancellationToken.None); } catch(IOException) {threw=true;}
                Assert(threw && File.ReadAllText(target)=="EXTERNAL CHANGE","Concurrent target change overwritten");
                Assert(Directory.GetFiles(root,"*.tmp").Length==0,"Temporary save files leaked");
                Console.WriteLine("SAFE_DOCUMENTS=PASS; noOp=True; multiFrame=True; explicitExport=True; exif=True; atomicFailure=True; cancellation=True; externalChange=True"); return 0;
            }
            catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { if(Path.GetFullPath(root).StartsWith(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)) Directory.Delete(root,true); }
        }
    }
}
