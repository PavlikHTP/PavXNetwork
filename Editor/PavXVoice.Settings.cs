using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEditor;
using UnityEngine.UIElements;

internal static partial class PavXVoice
{
    internal static bool Testing {get;private set;}

    internal static float Adjust(short[] pcm,int count,int percent)
    {
        double energy=0;
        for(int i=0;i<count;i++)
        {
            int value=Math.Max(-32768,Math.Min(32767,pcm[i]*percent/100));
            pcm[i]=(short)value;
            energy+=(double)value*value;
        }
        return (float)(10*Math.Log10(Math.Max(1e-8,energy/(count*1073741824.0))));
    }
    internal static bool Gate(float level,int minimum,ref int hang)
    {
        if(level>=minimum)hang=15;
        else if(hang>0)hang--;
        else return false;
        return true;
    }
#if UNITY_EDITOR_WIN
    const string Pref="PavX.Voice.";
    static volatile int binding=EditorPrefs.GetInt(Pref+"key",0x77);
    static volatile int threshold=EditorPrefs.GetInt(Pref+"gate",-38);
    static volatile int inputGain=EditorPrefs.GetInt(Pref+"mic",100);
    static volatile int outputGain=EditorPrefs.GetInt(Pref+"speaker",100);
    static bool automaticMode=EditorPrefs.GetBool(Pref+"auto",false);
    static bool bindingNow,waitForRelease;
    static bool WantsMic()
    {
        if(waitForRelease && !Down(binding))waitForRelease=false;
        return automaticMode || (!waitForRelease && Down(binding));
    }
    static double deadline;
    static readonly HashSet<int> previousKeys=new();
    static readonly List<string> inputs=new(),outputs=new();
    static string Prompt=>automaticMode?"Voice activation · listening":"Hold "+KeyName(binding)+" to talk";
    [DllImport("user32.dll")] static extern uint MapVirtualKeyW(uint code,uint type);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetKeyNameTextW(int code,StringBuilder text,int length);
    [DllImport("winmm.dll")] static extern uint waveOutGetNumDevs();
    [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll",ExactSpelling=true)] static extern uint waveOutGetDevCapsW(UIntPtr id,IntPtr caps,uint size);
    [DllImport("winmm.dll",ExactSpelling=true)] static extern uint waveInGetDevCapsW(UIntPtr id,IntPtr caps,uint size);

    static bool Down(int key)=>(GetAsyncKeyState(key)&0x8000)!=0;
    internal static string KeyName(int key)
    {
        if(key==4)return "Middle mouse";
        if(key==5 || key==6)return "Mouse "+(key-1);
        if(key>=112 && key<=135)return "F"+(key-111);
        if(key>=65 && key<=90 || key>=48 && key<=57)return ((char)key).ToString();
        int scan=(int)MapVirtualKeyW((uint)key,4);
        var name=new StringBuilder(80);
        if(GetKeyNameTextW((scan&255)<<16 | (scan>255?1<<24:0),name,80)>0)return name.ToString();
        return "Key "+key;
    }
    static void CheckBinding()
    {
        if(!Focused() || Now>deadline || Down(27)){bindingNow=false;return;}
        for(int i=4;i<255;i++)
        {
            if(i==16 || i==17 || i==18)continue;
            if(!Down(i)){previousKeys.Remove(i);continue;}
            if(previousKeys.Contains(i))continue;
            waitForRelease=true;
            binding=i;
            EditorPrefs.SetInt(Pref+"key",i);
            bindingNow=false;
            return;
        }
    }
    static void Enumerate(bool mic)
    {
        var devices=mic?inputs:outputs;
        devices.Clear();devices.Add("System default");
        uint count=mic?waveInGetNumDevs():waveOutGetNumDevs();
        // WAVEINCAPSW and WAVEOUTCAPSW both start with 8 bytes then 32 WCHARs.
        uint size=mic?80u:84u;
        var caps=Marshal.AllocHGlobal((int)size);
        try
        {
            for(uint i=0;i<count;i++)
            {
                uint result=mic?waveInGetDevCapsW((UIntPtr)i,caps,size):waveOutGetDevCapsW((UIntPtr)i,caps,size);
                string name=result==0?Marshal.PtrToStringUni(IntPtr.Add(caps,8),32).TrimEnd('\0'):"Device "+i;
                var label=name;
                for(int j=2;devices.Contains(label);j++)label=name+" ("+j+")";
                devices.Add(label);
            }
        }
        finally{Marshal.FreeHGlobal(caps);}
    }
    internal static void ScanDevices(){Enumerate(true);Enumerate(false);}
    static int DeviceIndex(bool mic)
    {
        var list=mic?inputs:outputs;
        if(list.Count==0)Enumerate(mic);
        return Math.Max(0,list.IndexOf(EditorPrefs.GetString(Pref+(mic?"input":"output"),"")))-1;
    }
    static void Restart()
    {
        StopTest();StopMic();Error="";
        foreach(var p in players.Values)p.Dispose();
        players.Clear();
    }
    static void StopTest()
    {
        if(!Testing)return;
        Testing=false;StopMic();
    }
    internal static void EndSetup()
    {
        bindingNow=false;
        StopTest();
    }
    internal static void Settings(VisualElement container,VisualElement body,VisualElement controls)
    {
        var panel=new ScrollView(){name="voiceSettings"};
        panel.style.display=DisplayStyle.None;
        panel.style.flexGrow=1;panel.style.flexBasis=0;
        container.Add(panel);
        var back=new Button(()=>{
            EndSetup();panel.style.display=DisplayStyle.None;body.style.display=DisplayStyle.Flex;
        }){text="‹  Back to chat"};
        panel.Add(back);
        var mode=new DropdownField("Mode",new List<string>{"Push-to-Talk","Voice activation"},automaticMode?1:0);
        panel.Add(mode);
        var key=new Button(()=>{
            EndSetup();StopMic();previousKeys.Clear();
            for(int i=4;i<255;i++)if(Down(i))previousKeys.Add(i);
            bindingNow=true;deadline=Now+10;
            panel.focusable=true;panel.Focus();
        }){name="rebind",text="Talk key   ·   "+KeyName(binding)};
        panel.RegisterCallback<KeyDownEvent>(e=>{
            if(!bindingNow)return;
            if(e.keyCode==UnityEngine.KeyCode.Escape)bindingNow=false;
            else CheckBinding();
            e.StopImmediatePropagation();
        },TrickleDown.TrickleDown);
        panel.Add(key);
        SliderInt Slider(string label,int min,int max,int value,Action<int> change)
        {
            var slider=new SliderInt(label,min,max){value=value,showInputField=true};
            slider.RegisterValueChangedCallback(e=>change(e.newValue));
            panel.Add(slider);
            return slider;
        }
        var gate=Slider("Threshold (dB)",-65,-10,threshold,v=>EditorPrefs.SetInt(Pref+"gate",threshold=v));
        void Mode()
        {
            key.style.display=automaticMode?DisplayStyle.None:DisplayStyle.Flex;
            gate.style.display=automaticMode?DisplayStyle.Flex:DisplayStyle.None;
        }
        Mode();
        mode.RegisterValueChangedCallback(e=>{
            EndSetup();StopMic();
            automaticMode=mode.index==1;
            EditorPrefs.SetBool(Pref+"auto",automaticMode);Mode();
        });
        var notice=new Label("Voice activation uses the mic while Voice is enabled and Unity has focus.");
        notice.style.whiteSpace=WhiteSpace.Normal;
        panel.Add(notice);
        DropdownField Device(string label,string pref)
        {
            var field=new DropdownField(label);
            field.RegisterValueChangedCallback(e=>{
                EditorPrefs.SetString(Pref+pref,e.newValue);Restart();
            });
            panel.Add(field);
            return field;
        }
        var source=Device("Microphone","input");
        var sink=Device("Speakers","output");
        void ListDevices()
        {
            ScanDevices();
            source.choices=new List<string>(inputs);sink.choices=new List<string>(outputs);
            source.SetValueWithoutNotify(inputs[DeviceIndex(true)+1]);
            sink.SetValueWithoutNotify(outputs[DeviceIndex(false)+1]);
        }
        panel.Add(new Button(()=>{Restart();ListDevices();}){text="Refresh devices"});
        Slider("Mic gain (%)",0,200,inputGain,v=>EditorPrefs.SetInt(Pref+"mic",inputGain=v));
        Slider("Voice volume (%)",0,200,outputGain,v=>EditorPrefs.SetInt(Pref+"speaker",outputGain=v));
        var test=new Button(()=>{
            if(Testing){StopTest();return;}
            EndSetup();StopMic();Error="";
            Testing=true;deadline=Now+30;
            try{input=new Mic();input.Start();}
            catch(Exception e){Error=e.Message;StopTest();}
        }){name="micTest",text="Test microphone · local only"};
        panel.Add(test);
        var meter=new ProgressBar(){lowValue=0,highValue=80,title="Input level"};
        panel.Add(meter);
        var state=new Label(){enableRichText=false};
        state.style.whiteSpace=WhiteSpace.Normal;
        panel.Add(state);
        controls.Add(new Button(()=>{
            ListDevices();body.style.display=DisplayStyle.None;panel.style.display=DisplayStyle.Flex;
        }){text="Settings"});
        panel.RegisterCallback<PointerDownEvent>(e=>{
            if(bindingNow && e.button>=2){CheckBinding();e.StopImmediatePropagation();}
        },TrickleDown.TrickleDown);
        panel.RegisterCallback<DetachFromPanelEvent>(_=>EndSetup());
        panel.schedule.Execute(()=>{
            if(panel.resolvedStyle.display==DisplayStyle.None)return;
            if(bindingNow)CheckBinding();
            if(Testing && (!Focused() || Now>=deadline || Error!=""))StopTest();
            key.text=bindingNow?"Press a key or mouse button · Esc cancels":"Talk key   ·   "+KeyName(binding);
            test.text=Testing?"Stop microphone test":"Test microphone · local only";
            float value=input?.level??-80;
            meter.value=value+80;
            meter.title=$"Input   {value:F0} dBFS";
            state.text=Status;
        }).Every(40);
    }
#else
    static string Prompt=>"Voice off";
    internal static void EndSetup(){}
    internal static void Settings(VisualElement container,VisualElement body,VisualElement controls){}
#endif
}
