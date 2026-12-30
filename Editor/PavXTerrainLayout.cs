using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Resolve approved Unity asset types by GUID. Never import arbitrary .asset files from a peer.
[Serializable]
internal sealed class PavXTerrainLayout
{
    [Serializable] public sealed class Grass
    {
        public string prefab,texture;
        public float minW,maxW,minH,maxH,noise,density;
        public Color dry,healthy;
        public int mode;
        public bool mesh,instanced;
    }
    public int height,alpha,detail,patch,scatter;
    public Vector3 size;
    public string[] layers,trees;
    public Grass[] grass;
    public float[] bends;
    static string Id(UnityEngine.Object o)=>o?AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(o)):"";
    static T Asset<T>(string guid) where T:UnityEngine.Object
    {
        if(string.IsNullOrEmpty(guid))return null;
        var asset=AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid));
        if(!asset)throw new InvalidDataException("Missing "+typeof(T).Name+" "+guid+". Install matching assets using Download Project.");
        return asset;
    }
    internal static string Describe(TerrainData d)
    {
        var trees=d.treePrototypes;
        return JsonUtility.ToJson(new PavXTerrainLayout {
            height=d.heightmapResolution,alpha=d.alphamapResolution,size=d.size,
            detail=d.detailResolution,patch=d.detailResolutionPerPatch,scatter=(int)d.detailScatterMode,
            layers=d.terrainLayers.Select(x=>Id(x)).ToArray(),
            trees=trees.Select(x=>Id(x.prefab)).ToArray(),bends=trees.Select(x=>x.bendFactor).ToArray(),
            grass=d.detailPrototypes.Select(x=>new Grass {
                prefab=Id(x.prototype),texture=Id(x.prototypeTexture),minW=x.minWidth,maxW=x.maxWidth,
                minH=x.minHeight,maxH=x.maxHeight,noise=x.noiseSpread,density=x.density,
                dry=x.dryColor,healthy=x.healthyColor,mode=(int)x.renderMode,mesh=x.usePrototypeMesh,instanced=x.useInstancing
            }).ToArray()
        });
    }
    internal TerrainData Create(Terrain terrain)
    {
        if(height<33 || height>4097 || !Mathf.IsPowerOfTwo(height-1) || alpha<16 || alpha>2048 ||
            !Mathf.IsPowerOfTwo(alpha) || detail<0 || detail>4096 || patch<8 || patch>128 ||
            detail%patch!=0 || layers.Length>32 || grass.Length>64 || trees.Length>512 || bends.Length!=trees.Length ||
            !PavXGuard.Finite(size.x,size.y,size.z) || size.x<=0 || size.y<=0 || size.z<=0 ||
            !Enum.IsDefined(typeof(DetailScatterMode),scatter))
            throw new InvalidDataException("Unsupported Terrain layout");
        var paint=layers.Select(Asset<TerrainLayer>).ToArray();
        var forest=trees.Select((id,i)=>new TreePrototype{prefab=Asset<GameObject>(id),bendFactor=bends[i]}).ToArray();
        var details=grass.Select(x=>new DetailPrototype {
            prototype=Asset<GameObject>(x.prefab),prototypeTexture=Asset<Texture2D>(x.texture),
            minWidth=x.minW,maxWidth=x.maxW,minHeight=x.minH,maxHeight=x.maxH,noiseSpread=x.noise,density=x.density,
            dryColor=x.dry,healthyColor=x.healthy,renderMode=(DetailRenderMode)x.mode,usePrototypeMesh=x.mesh,useInstancing=x.instanced
        }).ToArray();
        if(paint.Any(x=>!x) || forest.Any(x=>!x.prefab) || details.Any(x=>!x.Validate(out _)))
            throw new InvalidDataException("Invalid Terrain prototypes");
        var original=terrain.terrainData;
        var d=original && Describe(original)==JsonUtility.ToJson(this) ?
            UnityEngine.Object.Instantiate(original) : new TerrainData();
        if(d.heightmapResolution!=height)d.heightmapResolution=height;
        if(d.alphamapResolution!=alpha)d.alphamapResolution=alpha;
        d.SetDetailScatterMode((DetailScatterMode)scatter);
        if(d.detailResolution!=detail || d.detailResolutionPerPatch!=patch)d.SetDetailResolution(detail,patch);
        d.size=size; d.treePrototypes=forest; d.detailPrototypes=details;
        AssetDatabase.CreateAsset(d,AssetDatabase.GenerateUniqueAssetPath("Assets/PavX Terrain.asset"));
        // Unity persists generated alphamaps only when the terrain already has an asset path.
        d.terrainLayers=paint;
        terrain.terrainData=d;
        if(terrain.TryGetComponent<TerrainCollider>(out var collider))collider.terrainData=d;
        return d;
    }
}
