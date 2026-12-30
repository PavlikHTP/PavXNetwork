#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using LiteNetLib;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Core=PavXNetworkCore;
using Msg=PavXContextMessage;

// The host nominates one consenting editor. A separate authenticated link checks
// reachability and collects votes without opening the project to a second host.
[Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
internal static class PavXMigration
{
    [Serializable] sealed class Plan
    {
        public string epoch,ip,nick,key,ticket,owner;
        public int port,self,backup,count;
        public bool viewers,local,team;
        public string[] voters,editors;
        public bool Candidate=>self==backup;
    }

    static Plan plan;
    static readonly HashSet<int> volunteers=new(),ready=new(),confirmed=new();
    static readonly Dictionary<int,string> tickets=new();
    static readonly HashSet<string> allowed=new();
    static readonly Dictionary<NetPeer,string> votes=new();
    static NetManager control;
    static PavXWire channel;
    static NetPeer standby;
    static Socket reservation;
    static bool consent,armed,manual,lost,switching,commit,offered;
    static double deadline,when,quorumAt;
    static readonly HashSet<int> electorate=new();
    static double watchUntil;
    static int lostVotes,majority;
    static bool isolated;
    static string ticket,preferred;
    static Scene retained;
    static Dictionary<Scene,string> titles;
    internal static string Status {get;private set;}="";
    internal static bool Allowed=>consent;
    internal static bool Armed=>armed;
    internal static bool Pending=>lost || manual || commit;
    internal static bool Promoting=>switching && plan?.Candidate==true;
    internal static bool CanChoose(int id)=>Core.IsServer && Core.Ready && !Pending &&
        Core.Peers.ContainsKey(id) && volunteers.Contains(id) && !PavXGuard.ReadOnly.Contains(id);
    internal static bool Selected(int id)=>plan?.backup==id;
    internal static string Preferred=>preferred;
    internal static string Title(Scene scene)=>Promoting && titles.TryGetValue(scene,out var title)?title:null;
    internal static string Ticket=>ticket;
    internal static bool EditorTicket(string value)=>value!=null && allowed.Remove(value);
    static string NewKey()=>Guid.NewGuid().ToString("N");
    static bool Key(string s)=>Guid.TryParseExact(s,"N",out _);
    static double Now=>EditorApplication.timeSinceStartup;
    static bool Stable=>!EditorApplication.isCompiling && !EditorApplication.isUpdating &&
        !EditorApplication.isPlayingOrWillChangePlaymode && PrefabStageUtility.GetCurrentPrefabStage()==null &&
        !PavXRecovery.Receiving && !PavXContexts.InTransit;
    static void Set(string message)
    {
        Status=message;
        PavXLogManager.Log("[Migration] "+message);
    }

    static void Send(int id,string op,string text="",int arg=0)
    {
        if(Core.Manager?.GetPeerById(id) is NetPeer peer)
            Core.SendToPeer(peer,new Msg{Op="migration",Key=op,Text=text,Actor=arg});
    }
    static void All(string op,string text="")
    {
        foreach(int id in Core.Peers.Keys)Send(id,op,text);
    }
    static void CloseControl()
    {
        reservation?.Dispose();reservation=null;
        control?.Stop();control=null;channel=null;standby=null;
        votes.Clear();identities.Clear();
    }
    static void ClearPlan()
    {
        CloseControl();
        plan=null;ready.Clear();confirmed.Clear();tickets.Clear();
        manual=armed=lost=commit=offered=false;
        when=deadline=quorumAt=0;
        Status="";
    }
    internal static void Reset()
    {
        electorate.Clear();isolated=false;watchUntil=0;
        if(switching)return;
        ClearPlan();volunteers.Clear();allowed.Clear();
        consent=false;ticket=preferred=null;retained=default;titles=null;
    }
    static void Cancel(string reason)
    {
        if(Core.IsServer && plan!=null)All("cancel",plan.epoch);
        ClearPlan();
        if(reason!="")Set(reason);
    }
    // An isolated host must not keep accepting edits while a majority can elect its backup.
    internal static void Departed(int id,bool unexpected)
    {
        if(armed && !commit && plan.count>=2 && unexpected && tickets.ContainsKey(id))
        {
            electorate.Clear();
            electorate.UnionWith(tickets.Keys);
            lostVotes=0;majority=(plan.count+1)/2+1;
            watchUntil=Now+25;
        }
        if(electorate.Remove(id) && unexpected && Now<watchUntil && ++lostVotes>=majority)isolated=true;
        RosterChanged(id);
    }
    internal static void RosterChanged(int id)
    {
        if(!Core.IsServer)return;
        volunteers.Remove(id);electorate.Remove(id);
        if(plan!=null && !commit)Cancel("Participants changed. Choose a backup again.");
    }
    internal static void PermissionsChanged()
    {
        if(plan!=null)Cancel("Permissions changed. Choose a backup again.");
    }
    internal static void Allow(bool value)
    {
        if(Core.IsServer || !Core.Ready || Pending)return;
        consent=value;
        if(!value)ClearPlan();
        All(value?"allow":"deny");
    }

    internal static bool Choose(int id)
    {
        if(!CanChoose(id))return false;
        if(!Stable){Set("Finish scene transfers and close Prefab Mode before choosing a backup.");return false;}
        if(plan!=null)Cancel("");
        if(Core.Peers.Count!=Core.Manager.ConnectedPeersCount || Core.Peers.Keys.Any(p=>!volunteers.Contains(p)))
        {Set("Each guest must enable host migration in People.");return false;}
        var peer=(NetPeer)Core.Manager.GetPeerById(id);
        foreach(int actor in Core.Peers.Keys)tickets[actor]=NewKey();
        plan=new Plan{epoch=NewKey(),key=NewKey(),ip=peer.Address.ToString(),nick=Core.Peers[id].Info.Nick,
            backup=id,self=-1,count=Core.Peers.Count,owner=NewKey(),local=Core.LocalOnly,team=PavXTeam.Enabled,
            viewers=PavXGuard.GuestsReadOnly || PavXGuard.ReadOnly.Count>0};
        plan.ticket=plan.owner;
        deadline=Now+25;
        Offer(id);
        Set("Checking backup "+plan.nick+"…");
        return true;
    }

    static void Offer(int id)
    {
        var p=plan;
        var copy=new Plan{backup=p.backup,self=id,count=p.count,epoch=p.epoch,key=p.key,ip=p.ip,nick=p.nick,
            port=p.port,viewers=p.viewers,ticket=tickets[id],local=p.local,team=p.team};
        if(id==p.backup)
        {
            copy.voters=tickets.Where(x=>x.Key!=id).Select(x=>x.Value).ToArray();
            copy.editors=tickets.Where(x=>x.Key!=id && !PavXGuard.ReadOnly.Contains(x.Key)).Select(x=>x.Value).Append(p.owner).ToArray();
        }
        Send(id,"offer",JsonUtility.ToJson(copy));
    }

    static void StartControl()
    {
        bool server=plan.Candidate;
        var events=new EventBasedNetListener();
        control=new NetManager(events){IPv6Enabled=false,ReuseAddress=false,UpdateTime=25,DisconnectTimeout=15000};
        channel=new PavXWire(server,plan.key,p=>{
            if(!server){standby=p;channel.Send(p,System.Text.Encoding.ASCII.GetBytes(plan.ticket));}
        },(peer,reader)=>{
            if(server)
            {
                if(reader.AvailableBytes==32)
                {
                    string value=System.Text.Encoding.ASCII.GetString(reader.GetRemainingBytes());
                    if(!plan.voters.Contains(value))throw new FormatException();
                    channel.Send(peer,new byte[]{1});
                    identities[peer]=value;
                }
                else if(reader.AvailableBytes==1 && reader.GetByte()==2 && identities.TryGetValue(peer,out var token))
                    votes[peer]=token;
            }
            else if(reader.AvailableBytes==1)
            {
                byte op=reader.GetByte();
                if(op==1 && !lost)All("ready",plan.epoch);
                if(op==3 && lost && armed){commit=true;when=Now+.5;}
            }
        },new byte[4],_=>true);
        events.ConnectionRequestEvent+=r=>{
            if(!server || control.ConnectedPeersCount>=plan.count){r.Reject();return;}
            r.AcceptIfKey("PavX-Standby");
        };
        events.PeerConnectedEvent+=p=>channel.Open(p,Now);
        events.NetworkReceiveEvent+=(p,r,lane,method)=>{
            try{if(lane!=0 || r.AvailableBytes>512)throw new FormatException();channel.Read(p,r,Now,lane);}
            catch(Exception){p.Disconnect();}
            finally{r.Recycle();}
        };
        events.PeerDisconnectedEvent+=(p,info)=>{
            channel.Close(p);votes.Remove(p);identities.Remove(p);
            if(!server)
            {
                standby=null;
                if(!lost && !commit)All("failed",plan.epoch);
            }
        };
        bool local=Core.LocalOnly || plan.local;
        if(!(local?control.Start(IPAddress.Loopback,IPAddress.IPv6Loopback,0):control.Start(0)))
            throw new InvalidOperationException("Standby UDP unavailable");
        if(server)
        {
            plan.port=control.LocalPort;
            if(plan.team)
            {
                reservation=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp){ExclusiveAddressUse=true};
                reservation.Bind(new IPEndPoint(local?IPAddress.Loopback:IPAddress.Any,plan.port));
            }
            foreach(int id in Core.Peers.Keys)Send(id,"port",plan.epoch,plan.port);
        }
        else control.Connect(plan.ip,plan.port,"PavX-Standby");
    }
    static readonly Dictionary<NetPeer,string> identities=new();

    internal static void Receive(Msg m,NetPeer peer)
    {
        if(m.Text.Length>8192)return;
        if(Core.IsServer)
        {
            int id=peer.Id;
            if(commit)return;
            if(m.Key=="allow"){volunteers.Add(id);return;}
            if(m.Key=="deny"){RosterChanged(id);return;}
            if(plan==null || m.Text!=plan.epoch || !tickets.ContainsKey(id))return;
            if(m.Key=="failed"){Cancel("Backup unavailable.");return;}
            if(m.Key=="port" && id==plan.backup && !offered && m.Actor>=1024 && m.Actor<=65535)
            {
                plan.port=m.Actor;offered=true;ready.Add(id);
                foreach(var actor in tickets.Keys)if(actor!=id)Offer(actor);
            }
            if(m.Key=="ready" && offered)ready.Add(id);
            if(!armed && offered && ready.Count==plan.count)
            {
                armed=true;deadline=0;All("arm",plan.epoch);
                Set("Backup ready · "+plan.nick+(plan.count==1?" · manual only":""));
            }
            if(manual && m.Key=="prepared" && confirmed.Add(id) && confirmed.Count==plan.count)
            {
                commit=true;when=Now+.55;All("commit",plan.epoch);
            }
            return;
        }
        if(!consent || !Core.Ready || commit)return;
        if(m.Key=="offer" && !Pending)
        {
            Plan p;
            try{p=JsonUtility.FromJson<Plan>(m.Text);}catch(ArgumentException){return;}
            if(!Stable){if(p!=null && Key(p.epoch))All("failed",p.epoch);return;}
            if(p==null || !Key(p.epoch) || !Key(p.key) || !Key(p.ticket) || p.count<1 || p.count>32 ||
                p.team!=PavXTeam.Enabled || !IPAddress.TryParse(p.ip,out var ip) || ip.AddressFamily!=AddressFamily.InterNetwork ||
                (Core.LocalOnly || p.local) && !IPAddress.IsLoopback(ip) ||
                (p.Candidate?(PavXGuard.GuestsReadOnly || p.voters==null || p.voters.Length!=p.count-1 ||
                    p.editors==null || p.editors.Length>p.count || !p.editors.All(Key) || !p.voters.All(Key)):
                    (p.port<1024 || p.port>65535)))return;
            ClearPlan();plan=p;
            deadline=Now+30;
            try{StartControl();Set("Checking "+p.nick+"…");}
            catch(Exception e){All("failed",p.epoch);Cancel(e.Message);}
            return;
        }
        if(plan==null || m.Text!=plan.epoch)return;
        if(m.Key=="cancel"){Cancel("");return;}
        if(m.Key=="arm")
        {
            armed=true;deadline=0;
            Set((plan.Candidate?"You are the backup":"Backup · "+plan.nick)+(plan.count==1?" · manual only":""));
        }
        if(!armed)return;
        if(m.Key=="prepare")
        {
            if(!SafeCopy()){All("failed",plan.epoch);return;}
            manual=true;deadline=Now+60;All("prepared",plan.epoch);
        }
        if(m.Key=="commit" && manual)
        {
            commit=true;when=Now+(plan.Candidate?.75:1.35);
        }
    }

    static bool SafeCopy()
    {
        if(!Stable)return false;
        foreach(var scene in PavXContexts.Scenes.ToArray())
            if(scene.isDirty && !PavXRecovery.Backup(scene,"migration"))return false;
        return true;
    }

    internal static bool Transfer()
    {
        if(!Core.IsServer || !armed || Pending || !CanChoose(plan.backup))return false;
        if(!SafeCopy()){Set("Cannot transfer. Check backups, close Prefab Mode and finish scene transfers.");return false;}
        manual=true;deadline=Now+50;
        Set("Preparing host transfer…");
        All("prepare",plan.epoch);
        return true;
    }
    internal static void Disarm(){if(Core.IsServer && !Pending)Cancel("");}

    internal static bool Lost(bool unexpected)
    {
        if(commit)return true;
        if(!unexpected || !armed || !consent || plan==null || plan.count<2 || !Stable ||
            (plan.Candidate?PavXGuard.GuestsReadOnly:standby==null))
        {
            ClearPlan();return false;
        }
        lost=true;manual=false;deadline=Now+18;
        if(!plan.Candidate)channel.Send(standby,new byte[]{2});
        Set("Host lost · waiting for a majority");
        return true;
    }

    internal static bool Tick(double now)
    {
        if(isolated)
        {
            Core.Stop();
            Set("Lost contact with a majority. Hosting stopped to avoid conflicting edits.");
            return true;
        }
        if(plan==null)return false;
        control?.PollEvents();
        channel?.Expire(now);
        if(commit)
        {
            if(now>=when)Switch();
            return true;
        }
        if(lost && plan.Candidate && votes.Values.Distinct().Count()+1>(plan.count+1)/2)
        {
            if(quorumAt==0)quorumAt=now;
            if(votes.Count<plan.count-1 && now-quorumAt<1.5)return true;
            foreach(var p in votes.Keys)channel.Send(p,new byte[]{3});
            commit=true;when=now+.35;
            return true;
        }
        if(deadline!=0 && now>=deadline)
        {
            bool reconnect=lost;
            Cancel(reconnect?"No majority. Retrying original host.":"Backup setup timed out.");
            if(reconnect)PavXRecovery.Lost(false);
        }
        return lost;
    }

    static void Switch()
    {
        var p=plan;
        if(!SafeCopy())
        {
            Core.Stop();
            Set("Transfer halted. Save your changes and rejoin manually.");
            return;
        }
        var user=Core.LocalUser;
        var color=new Color(user.R,user.G,user.B);
        string secret=Core.MigrationPassword;
        int maximum=Core.MaxPeers,interval=Core.SyncIntervalMs;
        var history=PavXChat.Log.ToArray();
        titles=PavXContexts.Scenes.ToDictionary(s=>s,PavXContexts.WorkspaceTitle);
        retained=SceneManager.GetActiveScene();
        preferred=titles.TryGetValue(retained,out var path)?path:null;
        CloseControl();
        switching=true;
        try
        {
            allowed.Clear();volunteers.Clear();consent=false;
            PavXTeam.Configure(p.team);
            if(p.Candidate)
            {
                allowed.UnionWith(p.editors);
                ticket=null;
                PavXGuard.GuestsReadOnly=p.viewers;
                Core.StartHost(p.port,secret,user.Nick,color,maximum,interval,Core.LocalOnly || p.local);
                if(!Core.Ready || !Core.IsServer || Core.Manager.LocalPort!=p.port)throw new InvalidOperationException("Could not start replacement host");
                PavXChat.Log.AddRange(history);
                preferred=null;retained=default;
            }
            else
            {
                ticket=p.ticket;
                Core.JoinSavedScene(p.ip,p.port,secret,user.Nick,color,Core.LocalOnly || p.local,true);
                if(Core.Manager?.IsRunning!=true)throw new InvalidOperationException("Unable to rejoin");
            }
        }
        catch(Exception e)
        {
            switching=false;Core.Stop();Set("Migration stopped: "+e.Message);
            return;
        }
        finally{switching=false;titles=null;}
        ClearPlan();
        Set(p.Candidate?"Hosting on port "+p.port:"Joining "+p.nick+" at "+p.ip+":"+p.port);
    }

    internal static bool Retained(string path,out Scene scene)
    {
        scene=retained;
        return preferred==path && scene.IsValid() && scene.isLoaded && PavXRecovery.Receiving;
    }
    internal static void Joined()
    {
        preferred=null;retained=default;ticket=null;
        if(plan==null)Status="";
        if(consent)All("allow");
    }
}
#endif
