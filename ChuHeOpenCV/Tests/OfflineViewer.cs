// Smoke test local HTML on Windows using an existing WebView2 installation.
// This harness has no dependency on an existing Edge window or user profile.
using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
class OfflineViewer {
    [STAThread]
    static int Main(string[] args) {
        string sdk=args[0];
        AppDomain.CurrentDomain.AssemblyResolve+=(sender,e)=>{
            var file=Path.Combine(sdk,new AssemblyName(e.Name).Name+".dll");
            return File.Exists(file)?Assembly.LoadFrom(file):null;
        };
        return Check(args);
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static int Check(string[] args) {
        Application.EnableVisualStyles();
        var form=new Form {Width=1470,Height=1170,ShowInTaskbar=false,Opacity=0,StartPosition=FormStartPosition.Manual,Left=-32000,Top=-32000};
        var view=new WebView2 {Width=1450,Height=args[1].Contains("Replays")?1280:1160};
        form.Controls.Add(view);
        int result=1;
        form.Shown+=async delegate{
            try {
                var env=await CoreWebView2Environment.CreateAsync(null,Path.GetFullPath("Logs/OfflineWebView"));
                await view.EnsureCoreWebView2Async(env);
                var core=view.CoreWebView2;
                string[] file=args[1].Split('#');
                core.Navigate(new Uri(Path.GetFullPath(file[0])).AbsoluteUri+(file.Length>1?"#"+file[1]:""));
                string status="";
                for(int i=0;i<100;i++){
                    await Task.Delay(150);
                    status=await core.ExecuteScriptAsync("document.body?.innerText.slice(0,350)");
                    if((status.Contains(args[2])&&!status.Contains("\u8f7d\u5165\u4e2d"))||status.Contains("VIEW_ERROR"))break;
                }
                Console.WriteLine(status);
                if(args.Length>3){
                    await Task.Delay(900);
                    using(var image=File.Create(args[3]))
                        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,image);
                }
                if(status.Contains(args[2])&&!status.Contains("\u8f7d\u5165\u4e2d"))result=0;
            } catch(Exception ex) {Console.Error.WriteLine(ex);}
            finally{form.Close();}
        };
        Application.Run(form);
        return result;
    }
}
