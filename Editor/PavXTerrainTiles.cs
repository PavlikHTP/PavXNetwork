using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

// A cell covers the same normalized footprint on every raster, including the final height sample.
internal sealed class PavXTerrainTiles
{
    internal const int Height=0, Holes=1, Paint=2, Trees=3, Detail=4;
    internal readonly TerrainData Data;
    internal readonly int Grid, Layers, Details, TreeTypes;
    internal readonly Dictionary<int,List<TreeInstance>> Forest=new();
    internal PavXTerrainTiles(TerrainData d)
    {
        Data=d; Layers=d.alphamapLayers; Details=d.detailPrototypes.Length; TreeTypes=d.treePrototypes.Length;
        Grid=Mathf.NextPowerOfTwo(Mathf.Max(8,(d.heightmapResolution-1)/64,
            Layers>0 ? d.alphamapResolution/32 : 0, Details>0 ? (d.detailResolution+63)/64 : 0));
        IndexTrees();
    }
    int Cell(Vector3 p)=>Mathf.Clamp((int)(p.z*Grid),0,Grid-1)*Grid+Mathf.Clamp((int)(p.x*Grid),0,Grid-1);
    internal void IndexTrees()
    {
        Forest.Clear();
        foreach(var t in Data.treeInstances)
        {
            int c=Cell(t.position);
            if(!Forest.TryGetValue(c,out var list))Forest[c]=list=new();
            list.Add(t);
        }
    }
    internal int Size(int k)=>k switch {
        Height=>Data.heightmapResolution, Holes=>Data.holesResolution,
        Paint=>Layers==0?0:Data.alphamapResolution, Trees=>TreeTypes==0?0:Grid,
        >=Detail when k<Detail+Details=>Data.detailResolution, _=>0
    };
    internal RectInt Rect(int cell,int k)
    {
        int n=Size(k), x=cell%Grid,y=cell/Grid;
        int Edge(int i)=>i==Grid?n:i*(k==Height?n-1:n)/Grid;
        return new RectInt(Edge(x),Edge(y),Edge(x+1)-Edge(x),Edge(y+1)-Edge(y));
    }
    internal IEnumerable<(int cell,int kind)> Keys()
    {
        for(int k=0;k<Detail+Details;k++)
            if(Size(k)>0)for(int c=0;c<Grid*Grid;c++)
            {
                var r=Rect(c,k);
                if(r.width>0 && r.height>0)yield return (c,k);
            }
    }
    internal byte[] Read(int cell,int k)
    {
        var r=Rect(cell,k);
        if(k==Trees)
        {
            if(!Forest.TryGetValue(cell,out var trees))return Array.Empty<byte>();
            if(trees.Count> PavXTerrainPacket.Max/36)throw new InvalidDataException("Too many trees in a Terrain cell");
            using var stream=new MemoryStream(trees.Count*36);
            using var w=new BinaryWriter(stream);
            void Color(Color32 color){w.Write(color.r); w.Write(color.g); w.Write(color.b); w.Write(color.a);}
            foreach(var t in trees)
            {
                w.Write(t.position.x); w.Write(t.position.y); w.Write(t.position.z);
                w.Write(t.widthScale); w.Write(t.heightScale); w.Write(t.rotation);
                w.Write(t.prototypeIndex); Color(t.color); Color(t.lightmapColor);
            }
            return stream.ToArray();
        }
        Array values=k switch {
            Height=>Data.GetHeights(r.x,r.y,r.width,r.height),
            Holes=>Data.GetHoles(r.x,r.y,r.width,r.height),
            Paint=>Data.GetAlphamaps(r.x,r.y,r.width,r.height),
            _=>Data.GetDetailLayer(r.x,r.y,r.width,r.height,k-Detail)
        };
        var bytes=new byte[Buffer.ByteLength(values)];
        Buffer.BlockCopy(values,0,bytes,0,bytes.Length);
        return bytes;
    }
    internal bool TreesChanged, HeightsChanged;
    readonly List<TreeInstance> additions=new();
    bool rebuild;
    internal void Flush(bool syncHeight,Terrain terrain,bool commitTrees)
    {
        if(HeightsChanged && syncHeight){Data.SyncHeightmap(); HeightsChanged=false;}
        if(TreesChanged && commitTrees)
        {
            if(!rebuild && additions.Count<=64)
            {
                foreach(var tree in additions)terrain.AddTreeInstance(tree);
            }
            else
            {
                var all=new List<TreeInstance>();
                foreach(var list in Forest.Values)all.AddRange(list);
                Data.SetTreeInstances(all.ToArray(),false);
            }
            additions.Clear();rebuild=false;
            TreesChanged=false;
        }
    }
    internal void Apply(int cell,int k,byte[] bytes,PavXTerrainPacket delta=null)
    {
        if(cell<0 || cell>=Grid*Grid || Size(k)<=0)throw new InvalidDataException("Invalid Terrain channel");
        var r=Rect(cell,k);
        int x=r.x,y=r.y,w=r.width,h=r.height;
        if(w<=0 || h<=0)throw new InvalidDataException("Empty tile");
        if(k==Trees)
        {
            if(bytes.Length%36!=0)throw new InvalidDataException("Invalid trees");
            var list=new List<TreeInstance>();
            using var reader=new BinaryReader(new MemoryStream(bytes));
            Color32 Color()=>new(reader.ReadByte(),reader.ReadByte(),reader.ReadByte(),reader.ReadByte());
            while(reader.BaseStream.Position<bytes.Length)
            {
                var t=new TreeInstance {
                    position=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle()),
                    widthScale=reader.ReadSingle(),heightScale=reader.ReadSingle(),rotation=reader.ReadSingle(),
                    prototypeIndex=reader.ReadInt32(),color=Color(),lightmapColor=Color()
                };
                if(!PavXGuard.Finite(t.position.x,t.position.y,t.position.z,t.widthScale,t.heightScale,t.rotation) ||
                    t.position.x<0 || t.position.x>1 || t.position.z<0 || t.position.z>1 || Cell(t.position)!=cell ||
                    t.prototypeIndex<0 || t.prototypeIndex>=TreeTypes || t.widthScale<0 || t.heightScale<0)
                    throw new InvalidDataException("Invalid tree instance");
                list.Add(t);
            }
            // The common brush operation appends trees without changing existing instances.
            Forest.TryGetValue(cell,out var prior);
            int count=prior?.Count??0;
            if(count>list.Count)rebuild=true;
            for(int i=0;i<count && !rebuild;i++)
                if(!prior[i].Equals(list[i]))rebuild=true;
            if(!rebuild)for(int i=count;i<list.Count;i++)additions.Add(list[i]);
            Forest[cell]=list; TreesChanged=true;
            return;
        }
        int expected=w*h*(k==Holes?1:4)*(k==Paint?Layers:1);
        if(bytes.Length!=expected)throw new InvalidDataException("Invalid tile length");
        // Restrict native raster writes to the touched rows, including complete samples.
        if(delta!=null)
        {
            var span=delta.Unpack();
            int offset=BitConverter.ToInt32(span,0);
            int sample=(k==Holes?1:4)*(k==Paint?Layers:1);
            int first=offset/sample,last=(offset+span.Length-5)/sample;
            int row=first/w,rows=last/w-row+1;
            int col=rows==1?first%w:0,cols=rows==1?last-first+1:w;
            if(rows<h || cols<w)
            {
                var part=new byte[rows*cols*sample];
                Buffer.BlockCopy(bytes,(row*w+col)*sample,part,0,part.Length);
                bytes=part;x+=col;y+=row;w=cols;h=rows;
            }
        }
        void Copy(Array a)=>Buffer.BlockCopy(bytes,0,a,0,bytes.Length);
        if(k==Holes)
        {
            foreach(byte b in bytes)if(b>1)throw new InvalidDataException("Invalid hole");
            var a=new bool[h,w]; Copy(a); Data.SetHoles(x,y,a);
        }
        else if(k>=Detail)
        {
            var a=new int[h,w]; Copy(a);
            foreach(int n in a)if(n<0 || n>65535)throw new InvalidDataException("Invalid grass density");
            Data.SetDetailLayer(x,y,k-Detail,a);
        }
        else
        {
            for(int i=0;i<bytes.Length;i+=4)
            {
                float v=BitConverter.ToSingle(bytes,i);
                if(!(v>=0 && v<=1))throw new InvalidDataException("Invalid terrain sample");
            }
            if(k==Height)
            {
                var a=new float[h,w]; Copy(a); Data.SetHeightsDelayLOD(x,y,a); HeightsChanged=true;
            }
            else
            {
                var a=new float[h,w,Layers]; Copy(a); Data.SetAlphamaps(x,y,a);
            }
        }
    }
}
