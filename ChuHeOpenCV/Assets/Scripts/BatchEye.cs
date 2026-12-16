#if UNITY_5_3_OR_NEWER
using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;
using System;

namespace ChuHe
{
    // Use the actual Unity RGB shader, meshes and camera calibration. Only
    // the isolated trial is submitted. There is no UI or overhead render.
    internal sealed class BatchEye:IBatchCamera
    {
        readonly Camera eye;
        readonly CommandBuffer commands=new CommandBuffer(){name="Batch RGB"};
        readonly RenderTexture target;
        readonly Texture2D pixels;
        readonly Dictionary<string,Mesh> shapes=new Dictionary<string,Mesh>();
        readonly Dictionary<string,Material> materials=new Dictionary<string,Material>();
        readonly Dictionary<Part,Mesh> lookup=new Dictionary<Part,Mesh>();
        readonly byte[] bottom;
        readonly Rect rect;
        readonly int stride;
        public BatchEye(int w,int h){
            target=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32){antiAliasing=2};target.Create();
            pixels=new Texture2D(w,h,TextureFormat.RGB24,false);
            stride=w*3;bottom=new byte[stride*h];rect=new Rect(0,0,w,h);
            var go=new GameObject("Batch RGB"){hideFlags=HideFlags.HideAndDontSave};
            eye=go.AddComponent<Camera>();eye.enabled=false;eye.cullingMask=0;
            eye.clearFlags=CameraClearFlags.SolidColor;eye.backgroundColor=Lab.Col(0x0a121c);
            eye.nearClipPlane=.012f;eye.farClipPlane=14;eye.allowHDR=false;eye.targetTexture=target;
            eye.AddCommandBuffer(CameraEvent.AfterForwardOpaque,commands);
        }
        public void Capture(World world,byte[] rgb){
            var s=world.sim.s;var c=world.sim.cfg;
            if(!lookup.ContainsKey(world.parts[0])){
                // Cache identical components across trials; do not retain
                // a reference to any completed world.
                if(lookup.Count>1600)lookup.Clear();
                foreach(var p in world.parts){
                    string id=p.group+"/"+p.name;
                    if(!shapes.TryGetValue(id,out Mesh mesh))shapes[id]=mesh=Lab.MakeMesh(p);
                    lookup[p]=mesh;
                }
            }
            eye.transform.SetPositionAndRotation(Lab.Vec(s.car+new V(0,c.height,.073).Rot(s.cameraHeading)),
                                                 Quaternion.Euler((float)c.pitch,(float)s.cameraHeading,0));
            eye.fieldOfView=(float)c.fov;
            commands.Clear();
            for(int pass=0;pass<2;pass++)foreach(var p in world.parts){
                if((p.texture=="shade")!=(pass==1))continue;
                if(!materials.TryGetValue(p.texture,out Material mat)){
                    materials[p.texture]=mat=Lab.MakeMat(p.texture);
                    mat.SetFloat("_Gain",(float)c.exposure);
                }
                var pos=Lab.Vec(p.at);
                var rot=Quaternion.Euler(0,(float)p.yaw,0);
                if(p.kind==7){
                    var pivot=Lab.Vec(p.pivot);
                    var spin=Quaternion.Euler((float)p.roll,0,0);
                    pos+=rot*(pivot-spin*pivot);rot*=spin;
                }
                commands.DrawMesh(lookup[p],Matrix4x4.TRS(pos,rot,Vector3.one),mat,0,0);
            }
            var old=RenderTexture.active;
            try{
                eye.Render();RenderTexture.active=target;
                pixels.ReadPixels(rect,0,0,false);
                pixels.GetRawTextureData<byte>().CopyTo(bottom);
            }finally{RenderTexture.active=old;}
            for(int y=0;y<target.height;y++)Buffer.BlockCopy(bottom,y*stride,rgb,rgb.Length-(y+1)*stride,stride);
        }
        public void Dispose(){
            eye.RemoveCommandBuffer(CameraEvent.AfterForwardOpaque,commands);commands.Release();
            eye.targetTexture=null;target.Release();
            UnityEngine.Object.Destroy(target);UnityEngine.Object.Destroy(pixels);UnityEngine.Object.Destroy(eye.gameObject);
            foreach(var mesh in shapes.Values)UnityEngine.Object.Destroy(mesh);
            foreach(var mat in materials.Values)UnityEngine.Object.Destroy(mat);
        }
    }
}
#endif
