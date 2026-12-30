#if UNITY_EDITOR
using UnityEditor;

public static class PavXPropertyMapper
{
    public static string Pack<T>(T value) => PavXSerialization.Pack(value);

    public static string ReadGradient(SerializedProperty property) => Pack(property.gradientValue);

    public static void Apply(SerializedProperty prop, string value) => PavXSerialization.Apply(prop, value);
}
#endif
