#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine.UIElements;

internal static partial class PavXLivePreview
{
    static string Title(Kind kind)=>kind switch
    {
        Kind.Animation=>"Animation Clip",
        Kind.Particles=>"Particle System",
        Kind.Audio=>"Audio Source",
        Kind.VFX=>"Visual Effect Graph",
        _=>kind.ToString()
    };

    internal static void Bind(VisualElement panel)
    {
        var share=new Toggle{text="Share my Unity previews",name="sharePreviews",value=automatic,
            tooltip="Send preview playback to people in this workspace. Turning this off keeps your Unity preview running locally."};
        share.RegisterValueChangedCallback(e=>{
            automatic=e.newValue;
            EditorPrefs.SetBool(preference+"automatic",automatic);
            if(!automatic)
            {
                if(streams.TryGetValue(Local,out var active) && active.native)Stop();
                ResetSources();
            }
        });
        panel.Add(share);
        var label=new Label("Receive previews");
        label.AddToClassList("section");
        panel.Add(label);
        foreach(Kind kind in Enum.GetValues(typeof(Kind)))
        {
            var toggle=new Toggle{text=Title(kind),value=Enabled(kind),name="receive"+kind};
            toggle.RegisterValueChangedCallback(e=>Enable(kind,e.newValue));
            panel.Add(toggle);
        }
    }
}
#endif
