#if UNITY_5_3_OR_NEWER
using UnityEngine;
using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace ChuHe {
  public sealed class DV20Preview : MonoBehaviour {
    volatile bool stop;
    volatile TcpClient link;
    byte[] pending;
    Texture2D image;
    bool large=true, show=true, mask;
    int count;
    float last=-10, start, fps;
    Font font;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install(){
      if(Array.IndexOf(Environment.GetCommandLineArgs(),"-dv20")>=0)
        new GameObject("DV20 preview").AddComponent<DV20Preview>();
    }
    void Start(){
      Application.runInBackground=true;
      font=Font.CreateDynamicFontFromOSFont("Microsoft YaHei",18);
      image=new Texture2D(2,2,TextureFormat.RGB24,false);
      new Thread(Receive){IsBackground=true}.Start();
    }
    void Receive(){
      while(!stop){
        try{
          using(var c=new TcpClient()){
            link=c;c.Connect("127.0.0.1",18629);c.ReceiveTimeout=3500;
            using(var r=new BinaryReader(c.GetStream())){
              while(!stop){
                int n=r.ReadInt32();
                if(n<64||n>1500000)break;
                var b=r.ReadBytes(n);
                if(b.Length!=n)break;
                Interlocked.Exchange(ref pending,b);
              }
            }
          }
        }catch(Exception e) when(e is IOException||e is SocketException||e is ObjectDisposedException){}
        Thread.Sleep(400);
      }
    }
    void Update(){
      if(Input.GetKeyDown(KeyCode.F6))large=!large;
      if(Input.GetKeyDown(KeyCode.F7))mask=!mask;
      if(Input.GetKeyDown(KeyCode.F5))show=!show;
      var b=Interlocked.Exchange(ref pending,null);
      if(b==null||!image.LoadImage(b,false))return;
      last=Time.realtimeSinceStartup;
      if(count++==0){start=last;Debug.Log("DV20_LIVE "+image.width+"x"+image.height);}
      if(count%60==0){fps=(count-1)/Mathf.Max(.01f,last-start);Debug.Log("DV20_DECODED "+count+" fps="+fps);}
    }
    internal static DV20Preview Active;
    void Awake(){Active=this;}
    internal void DrawPreview(){
      if(!show||Event.current.type!=EventType.Repaint)return;
      var old=GUI.color;
      float w=Mathf.Min(Screen.width*(large?.62f:.32f),(Screen.height-104)*4f/3),h=w*.75f;
      float x=large?(Screen.width-w)/2:Screen.width-w-22,y=large?(Screen.height-h)/2:64;
      var style=new GUIStyle(GUI.skin.label){font=font,fontSize=w>540?17:13,alignment=TextAnchor.MiddleLeft};
      bool live=Time.realtimeSinceStartup-last<2;
      GUI.color=new Color(.035f,.08f,.12f,.99f);GUI.DrawTexture(new Rect(x-10,y-41,w+20,h+78),Texture2D.whiteTexture);
      GUI.color=live?new Color(.25f,1,.76f):Color.yellow;
      GUI.Label(new Rect(x,y-38,w,34),"龙芯  /  DV20     "+(live?(mask?"OpenCV 红色区域":"实时原图")+"   640 × 480   "+(fps>0?fps.ToString("F1")+" fps":""):"等待实时画面"),style);
      GUI.color=Color.white;
      if(live)GUI.DrawTextureWithTexCoords(new Rect(x,y,w,h),image,new Rect(mask?.5f:0,0,.5f,1));
      GUI.Label(new Rect(x,y+h,w,35),"F5  隐藏/显示     F6  大小     F7  原图/检测",style);
      GUI.color=old;
    }
    void OnDestroy(){if(Active==this)Active=null;stop=true;link?.Close();if(image)Destroy(image);if(font)Destroy(font);}
  }
}
#endif
