using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LiteNetLib;
using UnityEditor;
using UnityEngine;
using Core=PavXNetworkCore;
using Packet=PavXTerrainPacket;
using Tiles=PavXTerrainTiles;
using Key=System.ValueTuple<int,int>;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXTerrain
{
    const int Host=-1, SnapshotOwner=-2, Correction=-3, Confirm=-4;
    // A hot cell cannot repeatedly jump ahead of older edits during a long stroke.
    sealed class DirtyCells
    {
        readonly HashSet<Key> keys=new();
        readonly Queue<Key> order=new();
        internal void Add(Key key){if(keys.Add(key))order.Enqueue(key);}
        internal bool Remove(Key key)=>keys.Remove(key);
        internal bool Contains(Key key)=>keys.Contains(key);
        internal bool Next(out Key key)
        {
            while(order.Count>0){key=order.Dequeue();if(keys.Remove(key))return true;}
            key=default;return false;
        }
    }
    sealed class State
    {
        internal Terrain terrain;
        internal string id, layout;
        internal int epoch, dirty;
        internal Tiles tiles;
        internal bool started,loaded,failed,syncHeight,syncPaint,syncHoles;
        internal int vegetationCursor;
        internal bool scanDetails,scanAgain;
        readonly byte[] detailScratch=new byte[64*64*4];
        internal void CheckDetails()
        {
            if(!scanDetails || tiles.Details==0)return;
            // Read a contiguous block of cells per native call. Compare in place.
            int grid=tiles.Grid,side=Math.Min(grid,4),blocks=grid/side;
            double end=Now+.003;
            do
            {
                int layer=vegetationCursor%tiles.Details;
                int block=vegetationCursor/tiles.Details;
                int x=(block%blocks)*side,y=(block/blocks)*side;
                int k=Tiles.Detail+layer;
                var first=tiles.Rect(x+y*grid,k);
                var last=tiles.Rect(x+side-1+(y+side-1)*grid,k);
                int width=last.xMax-first.x,height=last.yMax-first.y;
                if(width>0 && height>0)
                {
                    var values=tiles.Data.GetDetailLayer(first.x,first.y,width,height,layer);
                    for(int j=y;j<y+side;j++)
                    for(int i=x;i<x+side;i++)
                    {
                        Key key=(i+j*grid,k);
                        if(!baseline.TryGetValue(key,out var old))continue;
                        var r=tiles.Rect(key.Item1,k);
                        int stride=r.width*4;
                        for(int row=0;row<r.height;row++)
                            Buffer.BlockCopy(values,((row+r.y-first.y)*width+r.x-first.x)*4,detailScratch,row*stride,stride);
                        if(!detailScratch.AsSpan(0,stride*r.height).SequenceEqual(old))changed.Add(key);
                    }
                }
                if(++vegetationCursor>=tiles.Details*blocks*blocks)
                {
                    vegetationCursor=0;scanDetails=scanAgain;scanAgain=false;
                }
            }while(scanDetails && Now<end);
        }
        internal readonly PavXTerrainLocks locks=new();
        internal readonly Dictionary<Key,byte[]> baseline=new();
        internal readonly Dictionary<Key,int> version=new();
        internal readonly DirtyCells changed=new();
        internal readonly Dictionary<Key,byte[]> pending=new();
        internal readonly HashSet<NetPeer> waiting=new();
        internal double nextHeight;
        internal readonly Dictionary<NetPeer,Queue<Key>> streams=new();
        internal readonly Dictionary<int,string> labels=new();
        internal double nextScan;
        internal int Version(Key key)=>version.TryGetValue(key,out var v)?v:0;
        internal State(string name,Terrain t,int generation,string json)
        {
            id=name; terrain=t; epoch=generation; layout=json; tiles=new Tiles(t.terrainData);
            dirty=EditorUtility.GetDirtyCount(tiles.Data);
        }
        internal void Mark(RectInt area,int kind)
        {
            int n=tiles.Grid, size=tiles.Size(kind);
            if(size==0)return;
            int First(int p)=>Mathf.Clamp(p*n/size-1,0,n-1);
            int Last(int p)=>Mathf.Clamp(p*n/size+1,0,n-1);
            for(int y=First(area.y);y<=Last(area.yMax);y++)
                for(int x=First(area.x);x<=Last(area.xMax);x++)
                {
                    int c=y*n+x;
                    if(tiles.Rect(c,kind).Overlaps(area))changed.Add((c,kind));
                }
        }
        internal void ScanVegetation()
        {
            if(tiles.TreeTypes>0)
            {
                tiles.IndexTrees();
                foreach(var c in tiles.Forest.Keys)changed.Add((c,Tiles.Trees));
                foreach(var pair in baseline)
                    if(pair.Key.Item2==Tiles.Trees && pair.Value.Length>0)changed.Add(pair.Key);
            }
            if(scanDetails)scanAgain=true;
            scanDetails=true;
        }
    }

    static readonly Dictionary<string,State> states=new();
    static readonly HashSet<string> unavailable=new();
    static readonly PavXLz4 codec=new();
    static readonly byte[] scratch=new byte[Packet.Max];
    // Batch small edits within one editor update. Never combine epochs or contexts.
    sealed class Batch
    {
        internal readonly LiteNetLib.Utils.NetDataWriter writer=new();
        internal string id;
        internal int epoch,count,expanded;
    }
    static readonly Dictionary<NetPeer,Batch> batches=new();
    static void SendBatch(NetPeer peer,Batch b)
    {
        if(b.count==0)return;
        var msg=new Packet{Id=b.id,Epoch=b.epoch,Channel=Packet.Batch,Data=b.writer.CopyData()};
        b.writer.Reset();b.count=b.expanded=0;
        Core.SendTerrain(peer,msg);
    }
    internal static void Route(NetPeer peer,Packet m)
    {
        if(!batches.TryGetValue(peer,out var b))batches[peer]=b=new Batch();
        int expanded=Math.Max(m.Data.Length,m.RawSize);
        if(m.Channel<0 || m.Data.Length>2048 || b.count>=64 || b.id!=m.Id || b.epoch!=m.Epoch ||
           b.writer.Length+m.Data.Length>8192 || b.expanded+expanded>1024*1024)SendBatch(peer,b);
        if(m.Channel<0 || m.Data.Length>2048){Core.SendTerrain(peer,m);return;}
        b.id=m.Id;b.epoch=m.Epoch;b.count++;b.expanded+=expanded;
        m.Serialize(b.writer);
    }
    static int sequence;
    static bool applying;
    static double nextDiscovery;
    static double Now=>EditorApplication.timeSinceStartup;
    static PavXTerrain()
    {
        SceneView.beforeSceneGui+=GuardBrush;
        TerrainCallbacks.heightmapChanged+=(t,r,synced)=>Mark(t,r,Tiles.Height,synced);
        TerrainCallbacks.textureChanged+=(t,name,r,synced)=>Mark(t,r,
            name==TerrainData.HolesTextureName?Tiles.Holes:Tiles.Paint,synced);
        Undo.undoRedoPerformed+=()=>{
            foreach(var s in states.Values)if(s.loaded && s.tiles.Data && EditorUtility.GetDirtyCount(s.tiles.Data)!=s.dirty)
            {
                foreach(var key in s.tiles.Keys())s.changed.Add(key);
                s.nextScan=0; s.dirty=-1;
            }
        };
    }
    static void Mark(Terrain t,RectInt r,int kind,bool synced)
    {
        if(applying || !t)return;
        foreach(var s in states.Values)if(s.terrain==t && s.tiles.Data==t.terrainData)
        {
            s.Mark(r,kind);
            if(!synced)
            {
                if(kind==Tiles.Height)s.syncHeight=true;
                if(kind==Tiles.Paint)s.syncPaint=true;
                if(kind==Tiles.Holes)s.syncHoles=true;
            }
        }
    }
    internal static bool Ready(string id)=>states.TryGetValue(id,out var s) && s.loaded && s.streams.Count==0;
    internal static void Reset(){batches.Clear();states.Clear(); unavailable.Clear(); nextDiscovery=0;}
    internal static void Close(NetPeer peer)
    {
        batches.Remove(peer);
        if(Core.IsServer && Core.Peers.Count==1 && Core.Peers.ContainsKey(peer.Id)){Reset();return;}
        foreach(var s in states.Values)
        {
            s.streams.Remove(peer);
            s.waiting.Remove(peer);
            s.locks.Release(peer.Id);
        }
    }
    internal static bool Busy(string id,int actor,bool subtree)
    {
        if(states.Count==0)return false;
        var go=GlobalIdManager.GetObject(id);
        foreach(var s in states.Values)
            if(s.terrain && (s.id==id || (subtree && go && s.terrain.transform.IsChildOf(go.transform))))
                foreach(int c in s.locks.Active(Now))if(s.locks.Owner(c,Now)!=actor)return true;
        return false;
    }
    static IEnumerable<NetPeer> Peers()
    {
        foreach(int id in Core.Peers.Keys)if(Core.Manager.GetPeerById(id) is NetPeer peer)yield return peer;
    }
    static void Begin(State s,NetPeer peer)
    {
        if(!PavXContexts.Subscribed(peer,PavXContexts.Id(s.terrain.gameObject)))return;
        Core.SendToPeer(peer,new Packet{Id=s.id,Epoch=s.epoch,Channel=Packet.Header,Data=Encoding.UTF8.GetBytes(s.layout)});
        s.waiting.Add(peer);
        s.streams[peer]=new Queue<Key>(s.tiles.Keys());
    }
    static void Discover(NetPeer joining=null,UnityEngine.SceneManagement.Scene? only=null)
    {
        foreach(var t in UnityEngine.Object.FindObjectsByType<Terrain>(FindObjectsInactive.Include))
        {
            if(only.HasValue && t.gameObject.scene!=only.Value)continue;
            if(!t.terrainData || !PavXContexts.Contains(t.gameObject) || PavXContexts.InPrefab(t.gameObject) || !GlobalIdManager.IsRegistered(t.gameObject))continue;
            string id=GlobalIdManager.GetId(t.gameObject,Core.LocalUser.Nick);
            if(!states.TryGetValue(id,out var s) || s.terrain!=t || s.tiles.Data!=t.terrainData)
            {
                s=new State(id,t,++sequence,PavXTerrainLayout.Describe(t.terrainData)){loaded=true};
                states[id]=s;
                foreach(var peer in Peers())Begin(s,peer);
            }
            else if(joining!=null)Begin(s,joining);
        }
    }
    internal static void Snapshot(NetPeer peer,UnityEngine.SceneManagement.Scene? only=null)=>Discover(peer,only);
    static Packet Make(State s,Key key,int owner,byte[] raw,byte[] prior=null)
    {
        if(raw.Length>Packet.Max)throw new InvalidDataException("Terrain cell too large");
        bool delta=false;
        if(prior!=null && prior.Length==raw.Length && raw.Length>8)
        {
            int start=0,end=raw.Length;
            while(start<end && raw[start]==prior[start])start++;
            while(end>start && raw[end-1]==prior[end-1])end--;
            if(end>start && end-start+4<raw.Length)
            {
                var span=new byte[end-start+4];
                Buffer.BlockCopy(BitConverter.GetBytes(start),0,span,0,4);
                Buffer.BlockCopy(raw,start,span,4,end-start);
                raw=span;delta=true;
            }
        }
        int n=codec.Encode(raw,raw.Length,scratch);
        var msg=new Packet{Id=s.id,Epoch=s.epoch,Cell=key.Item1,Channel=key.Item2,Owner=owner,
            Revision=s.Version(key),Data=raw,Delta=delta};
        if(n>0 && n<raw.Length)
        {
            msg.RawSize=raw.Length; msg.Data=new byte[n]; Buffer.BlockCopy(scratch,0,msg.Data,0,n);
        }
        return msg;
    }
    static void Stream(State s,NetPeer peer,Queue<Key> q,ref int budget)
    {
        if(s.waiting.Contains(peer))return;
        while(q.Count>0 && budget>0)
        {
            var key=q.Dequeue();
            if(!s.baseline.TryGetValue(key,out var raw))
                s.baseline[key]=raw=s.tiles.Read(key.Item1,key.Item2);
            var msg=Make(s,key,SnapshotOwner,raw);
            Core.SendToPeer(peer,msg);
            budget-=Math.Max(1024,msg.Data.Length);
        }
        if(q.Count!=0)return;
        Core.SendToPeer(peer,new Packet{Id=s.id,Epoch=s.epoch,Channel=Packet.End});
        s.streams.Remove(peer);
    }
    static void Restore(State s,Key key,byte[] data,Packet delta=null)
    {
        applying=true;
        try
        {
            // Preserve a local tree stroke made since the last vegetation scan.
            if(key.Item2==Tiles.Trees && !s.tiles.TreesChanged && s.loaded)s.tiles.IndexTrees();
            s.tiles.Apply(key.Item1,key.Item2,data,delta);
            s.baseline[key]=data;
            EditorUtility.SetDirty(s.tiles.Data);
        }
        finally {applying=false;}
    }
    static void Publish(State s,Key key,byte[] data,int actor,NetPeer sender,byte[] prior)
    {
        s.version[key]=s.Version(key)+1;
        s.baseline[key]=data;
        s.labels[key.Item1]=actor==Host?Core.LocalUser.Nick:Core.Peers[actor].Info?.Nick;
        var msg=Make(s,key,actor,data,prior);
        foreach(var p in Peers())
        {
            if(s.waiting.Contains(p))continue;
            if(p==sender)Core.SendToPeer(p,Make(s,key,Confirm,Array.Empty<byte>()));
            else Core.SendToPeer(p,s.streams.ContainsKey(p) && msg.Delta?Make(s,key,actor,data):msg);
        }
    }
    static void Local(State s,Key key)
    {
        if(!s.baseline.TryGetValue(key,out var old))return; // Snapshot will sample it.
        var raw=s.tiles.Read(key.Item1,key.Item2);
        if(raw.AsSpan().SequenceEqual(old))return;
        if(!s.locks.Take(key.Item1,Host,Now))
        {
            Restore(s,key,old);
            return;
        }
        if(Core.IsServer)Publish(s,key,raw,Host,null,old);
        else
        {
            s.pending[key]=raw;
            Core.SendMessage(Make(s,key,Host,raw,old));
        }
    }
    static void GuestEdit(State s,Key key,Packet m,NetPeer peer)
    {
        if(!s.baseline.TryGetValue(key,out var old))return;
        // An editor stroke may precede PollEvents in the same frame.
        if(s.changed.Remove(key))
        {
            Flush(s);
            Local(s,key);
            old=s.baseline[key];
        }
        int cell=key.Item1;
        if(s.streams.ContainsKey(peer) || PavXGuard.ReadOnly.Contains(peer.Id) ||
            m.Revision!=s.Version(key) || !s.locks.Take(cell,peer.Id,Now))
        {
            Core.SendToPeer(peer,Make(s,key,Correction,old));
            return;
        }
        var raw=m.Expand(old);
        Restore(s,key,raw,m.Delta?m:null);
        Publish(s,key,raw,peer.Id,peer,old);
    }
    internal static void Receive(Packet m,NetPeer peer)
    {
        if(m.Channel==Packet.Batch)
        {
            if(m.Data.Length>16384 || m.RawSize!=0)throw new InvalidDataException("Invalid Terrain batch");
            var reader=new LiteNetLib.Utils.NetDataReader(m.Data);
            int count=0,total=0;
            while(reader.AvailableBytes>0)
            {
                var item=new Packet();item.Deserialize(reader);
                total+=Math.Max(item.RawSize,item.Data.Length);
                if(item.Id!=m.Id || item.Epoch!=m.Epoch || item.Channel<0 || ++count>64 || total>1024*1024)
                    throw new InvalidDataException("Invalid Terrain batch entry");
                Receive(item,peer);
            }
            return;
        }
        if(!Core.IsServer && m.Channel==Packet.Header)
        {
            states.Remove(m.Id);
            unavailable.Remove(m.Id);
            var go=GlobalIdManager.GetObject(m.Id);
            void Respond(int channel)=>Core.SendToPeer(peer,new Packet{Id=m.Id,Epoch=m.Epoch,Channel=channel});
            if(!go || !go.TryGetComponent<Terrain>(out var t)){Respond(Packet.Unavailable);return;}
            try
            {
                string json=Encoding.UTF8.GetString(m.Unpack());
                JsonUtility.FromJson<PavXTerrainLayout>(json).Create(t);
                states[m.Id]=new State(m.Id,t,m.Epoch,json);
                Respond(Packet.Start);
            }
            catch(Exception e){Respond(Packet.Unavailable);unavailable.Add(m.Id); PavXLogManager.Log("[Terrain] "+e.Message,NetLogType.Warning);}
            return;
        }
        if(!states.TryGetValue(m.Id,out var s) || !s.terrain || !s.tiles.Data || s.failed ||
            s.epoch!=m.Epoch || s.terrain.terrainData!=s.tiles.Data || !PavXContexts.Contains(s.terrain.gameObject))return;
        if(Core.IsServer && (m.Channel==Packet.Start || m.Channel==Packet.Unavailable))
        {
            if(!s.waiting.Remove(peer))return;
            if(m.Channel==Packet.Unavailable)s.streams.Remove(peer);
            else Core.SendToPeer(peer,new Packet{Id=s.id,Epoch=s.epoch,Channel=Packet.Start});
            return;
        }
        // A new header on the scene channel can overtake data from an older snapshot.
        if(!Core.IsServer && m.Channel==Packet.Start){s.started=true;return;}
        if(!Core.IsServer && !s.started)return;
        if(!Core.IsServer && m.Channel==Packet.End)
        {
            Flush(s,true); s.loaded=true; s.dirty=EditorUtility.GetDirtyCount(s.tiles.Data);
            PavXLogManager.Log("[Terrain] Ready: "+s.terrain.name);
            return;
        }
        if(m.Channel<0 || s.tiles.Size(m.Channel)==0 || m.Cell<0 || m.Cell>=s.tiles.Grid*s.tiles.Grid)return;
        Key key=(m.Cell,m.Channel);
        if(Core.IsServer){GuestEdit(s,key,m,peer);return;}
        if(m.Delta && m.Revision!=s.Version(key)+1)throw new InvalidDataException("Stale Terrain delta");
        s.version[key]=m.Revision;
        if(m.Owner==Confirm)
        {
            if(s.pending.TryGetValue(key,out var sent))s.baseline[key]=sent;
            s.pending.Remove(key);s.changed.Add(key);return;
        }
        if(m.Owner==Correction)s.pending.Remove(key);
        if(m.Owner!=SnapshotOwner && m.Owner!=Correction)
        {
            s.locks.ReleaseCell(m.Cell);
            s.locks.Take(m.Cell,0,Now);
            s.labels[m.Cell]=m.Owner==Host?Core.Peers[peer.Id].Info?.Nick:"Remote";
        }
        s.baseline.TryGetValue(key,out var prior);
        var bytes=m.Expand(prior);
        if(m.Owner==SnapshotOwner && s.tiles.Read(m.Cell,m.Channel).AsSpan().SequenceEqual(bytes))
            s.baseline[key]=bytes;
        else Restore(s,key,bytes,m.Delta && !s.pending.ContainsKey(key) && !s.changed.Contains(key)?m:null);
    }
    static void Flush(State s,bool force=false)
    {
        applying=true;
        try
        {
            if(s.syncHeight){s.tiles.Data.SyncHeightmap();s.tiles.HeightsChanged=false;}
            if(s.syncPaint)s.tiles.Data.SyncTexture(TerrainData.AlphamapTextureName);
            if(s.syncHoles)s.tiles.Data.SyncTexture(TerrainData.HolesTextureName);
            s.syncHeight=s.syncPaint=s.syncHoles=false;
            bool height=s.tiles.HeightsChanged && (force || (s.loaded && Now>=s.nextHeight));
            if(height)s.nextHeight=Now+.05;
            s.tiles.Flush(height,s.terrain,s.loaded || force);
        }
        finally {applying=false;}
    }
    internal static void Tick(double now)
    {
        if(Core.IsServer && now>=nextDiscovery){nextDiscovery=now+0.75; Discover();}
        if(states.Count==0){batches.Clear();return;}
        int budget=128*1024;
        foreach(var s in states.Values.ToArray())
        {
            if(!s.terrain || !s.tiles.Data || s.terrain.terrainData!=s.tiles.Data ||
                !PavXContexts.Contains(s.terrain.gameObject)){states.Remove(s.id);continue;}
            try
            {
                Flush(s);
                if(!s.loaded)continue;
                if(now>=s.nextScan)
                {
                    s.nextScan=now+0.08;
                    int dirty=EditorUtility.GetDirtyCount(s.tiles.Data);
                    if(s.dirty!=dirty)
                    {
                        s.dirty=dirty;
                        if(PavXTerrainLayout.Describe(s.tiles.Data)!=s.layout)
                        {
                            if(!Core.IsServer)throw new InvalidOperationException("Change Terrain layers and prototypes on the host. Request a fresh host snapshot.");
                            states.Remove(s.id); nextDiscovery=0; continue;
                        }
                        s.ScanVegetation();
                    }
                }
                s.CheckDetails();
                double deadline=Now+.004;
                int bytes=0;
                while(s.changed.Next(out var key))
                {
                    if(!s.pending.ContainsKey(key))
                    {
                        Local(s,key);
                        if(s.baseline.TryGetValue(key,out var value))bytes+=value.Length;
                    }
                    if(Now>=deadline || bytes>=4*1024*1024)break;
                }
                Flush(s);
                if(budget>0)foreach(var pair in s.streams.ToArray())
                    Stream(s,pair.Key,pair.Value,ref budget);
            }
            catch(Exception e)
            {
                PavXLogManager.Log("[Terrain] "+e.Message,NetLogType.Error);
                s.loaded=false; s.failed=true;
            }
        }
        foreach(var pair in batches)SendBatch(pair.Key,pair.Value);
    }
    internal static string Status
    {
        get
        {
            if(unavailable.Count>0)return "\nTerrain assets unavailable. See Activity.";
            if(states.Count==0)return "";
            if(states.Values.Any(s=>s.failed))return "\nTerrain sync paused. See Activity.";
            int count=states.Values.Count(s=>!s.loaded || s.streams.Count>0);
            if(count>0)return $"\nSyncing {count} terrain(s)…";
            int locks=states.Values.Sum(s=>s.locks.Active(Now).Count());
            return $"\nTerrain ready   ·   {locks} locked regions";
        }
    }

    // Block the brush centre early. The host checks each overlapping cell again.
    static void GuardBrush(SceneView view)
    {
        var e=Event.current;
        if(states.Count==0 || e.button!=0 || e.alt ||
            (e.type!=EventType.MouseDown && e.type!=EventType.MouseDrag))return;
        if(!Selection.activeGameObject || !Selection.activeGameObject.TryGetComponent<Terrain>(out _))return;
        var ray=HandleUtility.GUIPointToWorldRay(e.mousePosition);
        if(!Physics.Raycast(ray,out var hit) || !(hit.collider is TerrainCollider))return;
        foreach(var s in states.Values)
        {
            if(!s.terrain || s.terrain.gameObject!=hit.collider.gameObject || !s.tiles.Data)continue;
            var p=hit.point-s.terrain.GetPosition();
            var size=s.tiles.Data.size;
            int n=s.tiles.Grid;
            int c=Mathf.Clamp((int)(p.x*n/size.x),0,n-1)+n*Mathf.Clamp((int)(p.z*n/size.z),0,n-1);
            int owner=s.locks.Owner(c,Now);
            if(!s.loaded || (owner!=Host && owner!=int.MinValue)){e.Use();return;}
            // Unity provides no changed rectangle for grass. Check the brush area first.
            if(s.tiles.Details>0)
            {
                for(int y=Math.Max(0,c/n-1);y<=Math.Min(n-1,c/n+1);y++)
                for(int x=Math.Max(0,c%n-1);x<=Math.Min(n-1,c%n+1);x++)
                for(int k=0;k<s.tiles.Details;k++)s.changed.Add((y*n+x,Tiles.Detail+k));
            }
            return;
        }
    }

    internal static void Draw()
    {
        if(Event.current.type!=EventType.Repaint)return;
        double now=Now;
        foreach(var s in states.Values)
        {
            if(!s.terrain || !s.tiles.Data)continue;
            int grid=s.tiles.Grid;
            var size=s.tiles.Data.size;
            foreach(int c in s.locks.Active(now))
            {
                if(s.locks.Owner(c,now)==Host)continue;
                Vector3 Point(float x,float y)
                {
                    float u=(c%grid+x)/grid,v=(c/grid+y)/grid;
                    return s.terrain.GetPosition()+new Vector3(u*size.x,s.tiles.Data.GetInterpolatedHeight(u,v)+0.15f,v*size.z);
                }
                using(new Handles.DrawingScope(new Color(1,.48f,.08f,.95f)))
                {
                    Handles.DrawPolyLine(Point(0,0),Point(0,1),Point(1,1),Point(1,0),Point(0,0));
                    if(s.labels.TryGetValue(c,out var label))Handles.Label(Point(.5f,.5f),label??"Locked");
                }
            }
        }
    }
}
