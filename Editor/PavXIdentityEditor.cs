using UnityEngine;
using UnityEditor;

[CustomEditor(typeof(PavXIdentity))]
[CanEditMultipleObjects]
public class PavXIdentityEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        
        GUI.enabled = false; 
        EditorGUILayout.PropertyField(serializedObject.FindProperty("NetworkId"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("OwnerNick"));
        GUI.enabled = true; 

        serializedObject.ApplyModifiedProperties();
    }
}