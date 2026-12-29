using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UIElements;

// Copy into Editor for an interactive test run. No scene objects or assets are modified.
public sealed class PavXEditorChecks : ScriptableObject
{
    [Serializable]
    public sealed class Data
    {
        public int number;
        public List<string> labels = new();
    }

    [SerializeField] public Dictionary<string, int> lookup = new();
    public Data[] entries = Array.Empty<Data>();
    [SerializeReference] public Data variant = new();
    public UnityEvent onChange = new();
    public RenderingLayerMask mask;

    [MenuItem("PavX/Run editor checks")]
    public static void Run()
    {
        if (PavXNetworkCore.Manager?.IsRunning == true || EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Run offline in Edit Mode.");
        var result = new List<string>();
        var source = CreateInstance<PavXEditorChecks>();
        var target = CreateInstance<PavXEditorChecks>();
        var script = MonoScript.FromScriptableObject(source);
        source.entries = new[] {new Data {number=14, labels=new List<string>{"alpha", "beta"}}, new Data {number=7}};
        source.variant.number=38;
        source.lookup.Add("first",123);
        source.lookup.Add("second",321);
        target.lookup.Add("old",0);
        source.mask=(RenderingLayerMask)0x80000001u;
        var listener = (UnityAction<string>)Delegate.CreateDelegate(typeof(UnityAction<string>),
            script, typeof(UnityEngine.Object).GetProperty("name").GetSetMethod());
        UnityEventTools.AddStringPersistentListener(source.onChange,listener,"new");
        UnityEventTools.AddStringPersistentListener(target.onChange,listener,"old");
        void Check(string name, Action test)
        {
            try { test(); result.Add("PASS "+name); }
            catch(Exception e) { result.Add("FAIL "+name+" "+e); }
        }
        void Require(bool isTrue)
        {
            if (!isTrue) throw new Exception("Mismatched value.");
        }
        try
        {
            void Sync(string field)
            {
                using var a=new SerializedObject(source);
                using var b=new SerializedObject(target);
                var p=a.FindProperty(field);
                if (p==null) throw new Exception("Not serialized");
                string data=PavXFieldTree.Pack(p);
                if (data==null) throw new Exception("No data.");
                PavXFieldTree.Apply(b.FindProperty(field),data);
                b.ApplyModifiedPropertiesWithoutUndo();
            }
            Check("nested arrays",()=>{ Sync("entries"); Require(target.entries.Length==2 && target.entries[0].number==14 &&
                target.entries[0].labels.SequenceEqual(new[]{"alpha","beta"}) && target.entries[1].number==7); });
            Check("dictionary",()=>{ Sync("lookup"); Require(target.lookup.Count==2 && target.lookup["first"]==123 && target.lookup["second"]==321); });
            Check("managed reference",()=>{ Sync("variant"); Require(target.variant.number==38); });
            Check("managed type mismatch",()=>{
                target.variant=null;
                try { Sync("variant"); }
                catch(InvalidOperationException) { Require(target.variant==null); return; }
                throw new Exception("Accepted mismatched reference");
            });
            Check("event argument",()=>{
                Sync("onChange");
                using var b=new SerializedObject(target);
                Require(b.FindProperty("onChange.m_PersistentCalls.m_Calls.Array.data[0].m_Arguments.m_StringArgument").stringValue=="new");
            });
            Check("rendering layers",()=>{
                using var a=new SerializedObject(source);
                using var b=new SerializedObject(target);
                var p=a.FindProperty("mask");
                PavXPropertyMapper.Apply(b.FindProperty("mask"),PavXComponentManager.GetValueAsString(p));
                b.ApplyModifiedPropertiesWithoutUndo();
                Require((uint)target.mask==0x80000001u);
            });
            Check("UI",()=>{
                var root=EditorWindow.GetWindow<PavXNetworkWindow>().rootVisualElement;
                Require(root.Q<DropdownField>("mode").choices.SequenceEqual(new[]{"Scene Only","Collaborative Project"}) && root.Q<TextField>("password").isPasswordField &&
                    root.Q<ListView>("logs").virtualizationMethod==CollectionVirtualizationMethod.DynamicHeight &&
                    root.Q<Button>("launch") != null && root.Q<Button>("repair") != null);
            });
            Check("second editor controls",()=>{
                PavXNetworkWindow.ShowTest();
                var root=EditorWindow.GetWindow<PavXNetworkWindow>().rootVisualElement;
                Require(root.Q<Button>("quickTest").text=="Host + Open Second Editor" &&
                    root.Q<Button>("localLaunch").text=="Host + Open Client" &&
                    root.Q<Button>("openOnly").text=="Open Only" &&
                    root.Q<Label>("clientPath").text==PavXLocalTest.Folder &&
                    root.Q<ProgressBar>("testProgress")!=null &&
                    root.Q<Button>("cancelCopy")!=null);
            });
            Check("health",()=>{ PavXHealth.Scan(); Require(PavXHealth.Report.Contains(Application.unityVersion)); });
        }
        finally
        {
            DestroyImmediate(source);
            DestroyImmediate(target);
            var report=string.Join("\n",result);
            File.WriteAllText(Path.Combine(Path.GetTempPath(),"pavx-editor-checks.txt"),report);
            Debug.Log(report);
        }
        if(result.Any(line=>line.StartsWith("FAIL ")))throw new Exception("PavX editor checks failed.");
    }
}
