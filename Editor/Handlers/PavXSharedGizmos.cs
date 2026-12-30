#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using LiteNetLib;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;
using Core = PavXNetworkCore;

[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXSharedGizmos
{
    [Serializable] internal struct State
    {
        public Tool tool;
        public int axes;
        public bool local;
        public Vector3 offset;
        public Quaternion frame;
        public Vector3 halfSize;
        public Vector2 rectCenter;
        public bool box;
    }

    static readonly Dictionary<int,(string id,State state,double expires)> remote=new();
    static Transform previous;
    static Vector3 position,scale;
    static Quaternion rotation;
    static State sent;
    static double next,refresh,highlight;
    static int axes;

    internal static void Clear()
    {
        remote.Clear();
        previous=null;
        sent=default;
        next=refresh=highlight=0;
        axes=0;
    }

    static bool Supported(Tool tool)=>tool==Tool.Move || tool==Tool.Scale || tool==Tool.Rotate ||
        tool==Tool.Rect || tool==Tool.Transform;

    internal static State Shape(Transform t,Tool tool)
    {
        if(ToolManager.activeToolType?.FullName=="UnityEditor.BoxPrimitiveColliderTool" &&
            t.TryGetComponent<BoxCollider>(out var collider))
        {
            var size=Vector3.Scale(t.lossyScale,collider.size);
            return new State{tool=Tool.Custom,box=true,frame=t.rotation,
                offset=t.TransformPoint(collider.center)-t.position,
                halfSize=new Vector3(Mathf.Abs(size.x),Mathf.Abs(size.y),Mathf.Abs(size.z))*.5f};
        }
        var state=new State{tool=tool};
        if(tool==Tool.Rect)
        {
            var rect=Tools.handleRect;
            state.rectCenter=rect.center;
            state.halfSize=rect.size*.5f;
            state.frame=Tools.handleRectRotation;
        }
        return state;
    }

    // Infer which axes changed without touching Unity's control IDs or consuming input.
    static int Changed(Vector3 delta)
    {
        float threshold=Mathf.Max(Mathf.Abs(delta.x),Mathf.Abs(delta.y),Mathf.Abs(delta.z))*.04f;
        return (Mathf.Abs(delta.x)>threshold?1:0) | (Mathf.Abs(delta.y)>threshold?2:0) |
            (Mathf.Abs(delta.z)>threshold?4:0);
    }

    internal static void Capture(SceneView view)
    {
        if(Event.current.type!=EventType.Repaint || view!=SceneView.lastActiveSceneView || Core.Peers.Count==0)return;
        double now=EditorApplication.timeSinceStartup;
        if(now<next)return;
        next=now+.05;
        var t=Selection.activeTransform;
        var state=t?Shape(t,Tools.current):default;
        var tool=state.tool;
        if(!t || (!state.box && (!Supported(tool) || Tools.hidden)) || (!Core.IsServer && PavXGuard.GuestsReadOnly) ||
            !GlobalIdManager.IsRegistered(t.gameObject) || !PavXContexts.VisibleToLocal(t.gameObject) ||
            PavXSelectionHandler.IsObjectLocked(t.gameObject.GetEntityId(),out _) || t.TryGetComponent<Terrain>(out _))
        {
            if(previous && GlobalIdManager.IsRegistered(previous.gameObject))Publish(previous.gameObject,new State{tool=Tool.None});
            previous=null;
            return;
        }

        bool local=tool==Tool.Scale || Tools.pivotRotation==PivotRotation.Local;
        bool reset=t!=previous || tool!=sent.tool || local!=sent.local;
        if(reset || GUIUtility.hotControl==0)axes=0;
        else
        {
            var basis=local?Quaternion.Inverse(rotation):Quaternion.identity;
            Vector3 delta;
            if(tool==Tool.Rotate || (tool==Tool.Transform && t.rotation!=rotation))
            {
                (t.rotation*Quaternion.Inverse(rotation)).ToAngleAxis(out float angle,out Vector3 axis);
                delta=angle>.0001f && angle<359.9999f?basis*axis:Vector3.zero;
            }
            else if(state.box || tool==Tool.Rect)delta=state.halfSize-sent.halfSize;
            else delta=tool==Tool.Scale || (tool==Tool.Transform && t.localScale!=scale)
                ?t.localScale-scale:basis*(t.position-position);
            if(delta.sqrMagnitude>1e-12f){axes=Changed(delta);highlight=now+.18;}
            else if(now>highlight)axes=0;
        }
        previous=t;
        position=t.position;
        rotation=t.rotation;
        scale=t.localScale;
        if(!state.box)state.offset=Tools.handlePosition-position;
        state.axes=axes;
        state.local=local;
        if(!reset && sent.axes==axes && (sent.offset-state.offset).sqrMagnitude<1e-8f &&
            sent.halfSize==state.halfSize && sent.rectCenter==state.rectCenter &&
            (!(state.box || tool==Tool.Rect) || sent.frame==state.frame) && now<refresh)return;
        sent=state;
        refresh=now+1.5;
        Publish(t.gameObject,sent);
    }

    internal static void Publish(GameObject target,State state)
    {
        var msg=new PavXContextMessage{Op="gizmo",Actor=-1,Key=GlobalIdManager.GetId(target,Core.LocalUser.Nick),
            Text=JsonUtility.ToJson(state)};
        foreach(var id in Core.Peers.Keys)
            if(Core.Manager.GetPeerById(id) is NetPeer peer)Core.SendToPeer(peer,msg);
    }

    internal static void Receive(PavXContextMessage msg,NetPeer sender)
    {
        if(msg.Text.Length>640 || !Guid.TryParseExact(msg.Key,"D",out _))return;
        if(Core.IsServer)
        {
            if(PavXGuard.ReadOnly.Contains(sender.Id) || !PavXSession.Owns(sender.Id,msg.Key))return;
            msg.Actor=sender.Id;
        }
        State state;
        try{state=JsonUtility.FromJson<State>(msg.Text);}catch(ArgumentException){return;}
        if(state.box ? state.tool!=Tool.Custom : state.tool!=Tool.None && !Supported(state.tool))return;
        if(state.box || state.tool==Tool.Rect)
        {
            var q=state.frame;
            if(!PavXGuard.Finite(q.x,q.y,q.z,q.w,state.halfSize.x,state.halfSize.y,state.halfSize.z,
                state.rectCenter.x,state.rectCenter.y) || Mathf.Abs(Quaternion.Dot(q,q)-1)>.001f)return;
        }
        if(state.axes<0 || state.axes>7 ||
            !PavXGuard.Finite(state.offset.x,state.offset.y,state.offset.z))return;
        if(state.tool==Tool.None)remote.Remove(msg.Actor);
        else remote[msg.Actor]=(msg.Key,state,EditorApplication.timeSinceStartup+5);
        if(Core.IsServer)
            foreach(int id in Core.Peers.Keys)
                if(id!=sender.Id && Core.Manager.GetPeerById(id) is NetPeer peer)Core.SendToPeer(peer,msg);
        SceneView.RepaintAll();
    }

    internal static bool TryGet(int actor,out GameObject go,out State state)
    {
        go=null;state=default;
        if(PavXPresence.IsHidden(actor) || PavXPresence.GizmosHidden || !remote.TryGetValue(actor,out var entry) ||
            entry.expires<EditorApplication.timeSinceStartup)return false;
        go=GlobalIdManager.GetObject(entry.id);
        state=entry.state;
        return go && PavXSelectionHandler.SelectedBy(actor,go) && PavXContexts.VisibleToLocal(go);
    }

    static void DrawBox(Vector3 center,State state)
    {
        var green=new Color(.55f,1f,.54f,.95f);
        using var scope=new Handles.DrawingScope(green,Matrix4x4.TRS(center,state.frame,Vector3.one));
        Handles.DrawWireCube(Vector3.zero,2*state.halfSize);
        for(int i=0;i<3;i++)
        {
            Handles.color=(state.axes&(1<<i))!=0?Handles.selectedColor:green;
            var point=Vector3.zero;
            point[i]=state.halfSize[i];
            Handles.CubeHandleCap(0,point,Quaternion.identity,HandleUtility.GetHandleSize(point)*.065f,EventType.Repaint);
            Handles.CubeHandleCap(0,-point,Quaternion.identity,HandleUtility.GetHandleSize(-point)*.065f,EventType.Repaint);
        }
    }

    static void DrawRect(Vector3 pivot,State state,Color neutral,Camera camera)
    {
        var center=pivot+state.frame*(Vector3)state.rectCenter;
        var x=state.frame*Vector3.right*state.halfSize.x;
        var y=state.frame*Vector3.up*state.halfSize.y;
        var normal=camera.transform.forward;
        Handles.color=neutral;
        Handles.DrawLine(center-x-y,center+x-y,2);
        Handles.DrawLine(center+x-y,center+x+y,2);
        Handles.DrawLine(center+x+y,center-x+y,2);
        Handles.DrawLine(center-x+y,center-x-y,2);
        for(int i=0;i<4;i++)
        {
            var corner=center+((i&1)==0?-x:x)+((i&2)==0?-y:y);
            float radius=HandleUtility.GetHandleSize(corner)*.055f;
            Handles.color=Color.black;
            Handles.DrawSolidDisc(corner,normal,radius*1.25f);
            Handles.color=state.axes!=0?Handles.selectedColor:new Color(.24f,.68f,1);
            Handles.DrawSolidDisc(corner,normal,radius);
        }
        Handles.color=neutral;
        Handles.DrawWireDisc(pivot,normal,HandleUtility.GetHandleSize(pivot)*.075f,2);
    }

    internal static void Draw(Camera camera,int actor)
    {
        if(!TryGet(actor,out var go,out var state) || !go.activeInHierarchy ||
            SceneVisibilityManager.instance.IsHidden(go) || (camera.cullingMask & (1<<go.layer))==0)return;
        var center=go.transform.position+state.offset;
        if(camera.WorldToViewportPoint(center).z<=camera.nearClipPlane)return;
        var orientation=state.local?go.transform.rotation:Quaternion.identity;
        float size=HandleUtility.GetHandleSize(center)*.87f;
        var neutral=Handles.centerColor;
        using var scope=new Handles.DrawingScope(neutral,Matrix4x4.identity);
        if(state.box)
        {
            DrawBox(center,state);
            return;
        }
        if(state.tool==Tool.Rect)
        {
            DrawRect(center,state,neutral,camera);
            return;
        }
        bool combined=state.tool==Tool.Transform;
        for(int i=0;i<3;i++)
        {
            var direction=orientation*(i==0?Vector3.right:i==1?Vector3.up:Vector3.forward);
            var color=i==0?Handles.xAxisColor:i==1?Handles.yAxisColor:Handles.zAxisColor;
            bool active=(state.axes&(1<<i))!=0;
            color=Color.Lerp(color,i==0?Color.red:i==1?Color.green:Color.blue,.32f);
            color.a=state.axes==0?1f:.52f;
            Handles.color=active?Handles.selectedColor:color;
            float width=active?4f:2f;
            if(state.tool==Tool.Rotate || combined)
                Handles.DrawWireDisc(center,direction,size*(combined?1.12f:.82f),width);
            if(state.tool!=Tool.Rotate)
            {
                var end=center+direction*size;
                Handles.DrawLine(center,end,width);
                if(combined)Handles.CubeHandleCap(0,center+direction*size*.6f,orientation,size*.115f,EventType.Repaint);
                if(state.tool==Tool.Move || combined)
                    Handles.ConeHandleCap(0,end,Quaternion.LookRotation(direction,orientation*(i==1?Vector3.forward:Vector3.up)),size*.19f,EventType.Repaint);
                else Handles.CubeHandleCap(0,end,orientation,size*.14f,EventType.Repaint);
            }
        }
        Handles.color=new Color(neutral.r,neutral.g,neutral.b,.72f);
        Handles.DrawWireDisc(center,camera.transform.forward,size*(combined?1.2f:state.tool==Tool.Rotate?.91f:.105f),2f);
        Handles.color=neutral;
        if(combined)Handles.CubeHandleCap(0,center,orientation,size*.13f,EventType.Repaint);
    }
}
#endif
