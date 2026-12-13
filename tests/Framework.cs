// Compile-only substitutes for the Windows dependencies. No patching or rendering.
// By default tests invoke hooks directly. Define HARMONYX to test the real patcher.
using System;
using System.Collections.Generic;
using System.Reflection;

public enum CraftStatus { OK }
namespace BepInEx.Configuration {
    public class ConfigEntry<T> { public T Value; }
    public class ConfigFile {
        public bool SaveOnConfigSet=true;
        public ConfigEntry<T> Bind<T>(string section,string key,T val,string doc) { return new ConfigEntry<T>{Value=val}; }
        public void Save() {}
    }
}
namespace BepInEx {
    public class BepInPlugin : Attribute { public BepInPlugin(string id,string name,string version) {} }
    public class BaseUnityPlugin {
        protected Configuration.ConfigFile Config=new Configuration.ConfigFile();
        protected Log Logger=new Log();
    }
    public class Log {
        public void LogInfo(object o) {}
        public void LogError(object o) { throw new Exception(o.ToString()); }
        public static readonly List<string> Warnings=new List<string>();
        public void LogWarning(object o) { Warnings.Add(o.ToString()); }
    }
}
#if !HARMONYX
namespace HarmonyLib {
    public class Harmony {
        public Harmony(string id) {}
        public void Patch(MethodInfo m,HarmonyMethod prefix=null,HarmonyMethod postfix=null) {
            if(m==null) throw new Exception("Missing original");
        }
        public void UnpatchSelf() {}
        public static Harmony GetPatchInfo(MethodInfo m) { return null; }
        public List<Harmony> Postfixes;
        public string owner;
        public MethodInfo PatchMethod;
    }
    public class HarmonyMethod {
        public int priority;
        public string[] before,after;
        public HarmonyMethod(MethodInfo m) { if(m==null) throw new Exception("Missing hook"); }
    }
    public static class Priority { public const int First=800, Last=0; }
}
#endif
namespace UnityEngine {
    public enum KeyCode { F9 }
    public static class Application { public static string dataPath; }
    public static class Time { public static float realtimeSinceStartup=1; }
    public static class Input { public static bool GetKeyDown(KeyCode key) {return false;} }
    public static class Mathf {
        public static float Max(float a,float b) {return Math.Max(a,b);}
        public static float Min(float a,float b) {return Math.Min(a,b);}
        public static float Clamp(float v,float a,float b) {return Max(a,Min(v,b));}
        public static float Clamp01(float v) {return Clamp(v,0,1);}
    }
    public enum TextureFormat { RGBA32 }
    public enum HideFlags { HideAndDontSave }
    public enum FilterMode { Point }
    public enum TextureWrapMode { Clamp }
    public enum ImagePosition { ImageLeft }
    public enum FontStyle { Bold, Normal }
    public enum TextAnchor { MiddleCenter, MiddleRight }
    public enum EventType { Repaint }
    public class Event { public static Event current; public EventType type; }
    public class Object { public static void Destroy(object obj) {} }
    public class Texture2D {
        public static Texture2D whiteTexture;
        public HideFlags hideFlags; public FilterMode filterMode; public TextureWrapMode wrapMode;
        public Texture2D(int a,int b,TextureFormat f,bool c) {}
        public void SetPixel(int x,int y,Color c) {}
        public void Apply(bool a,bool b) {}
    }
    public struct Vector2 { public static Vector2 zero; }
    public struct Vector3 {
        public float x,y,z;
        public Vector3(float x,float y,float z) {this.x=x;this.y=y;this.z=z;}
        public static Vector3 operator -(Vector3 a,Vector3 b) {return new Vector3(a.x-b.x,a.y-b.y,a.z-b.z);}
        public float sqrMagnitude {get{return x*x+y*y+z*z;}}
    }
    public class Quaternion { public static Quaternion identity; }
    public class Matrix4x4 { public static Matrix4x4 TRS(params object[] o) {return null;} }
    public static class Screen { public static int width,height; }
    public class Color {
        public float r,g,b; public static Color white;
        public Color(float r,float g,float b,float a=1) {}
        public static Color Lerp(Color a,Color b,float t) {return a;}
    }
    public class Rect { public float x,y,width,height; public Rect(float x,float y,float w,float h) {} }
    public class RectOffset { public RectOffset(params int[] p) {} }
    public class GUIStyle {
        public GUIStyle(GUIStyle copy=null) {}
        public GUIStyle normal,hover,active,focused,onNormal,onHover;
        public bool wordWrap,richText; public FontStyle fontStyle; public int fontSize;
        public RectOffset border,padding,margin; public Color textColor; public Texture2D background;
        public TextAnchor alignment; public ImagePosition imagePosition;
        public float CalcHeight(GUIContent c,float w) {return 0;}
    }
    public class GUIContent { public GUIContent(string s,Texture2D t=null) {} }
    public class GUI {
        public static GUI skin; public GUIStyle label,button,textField,toggle;
        public static Matrix4x4 matrix; public static bool enabled; public static int depth;
        public static Color color,backgroundColor,contentColor;
        public static void Label(params object[] args) {}
        public static void DrawTexture(params object[] args) {}
    }
    public class GUILayoutOption {}
    public static class GUILayoutUtility { public static Rect GetRect(params object[] args) {return null;} }
    public static class GUILayout {
        public static Action<string> OnLabel;
        public static string Click;
        public static void Label(params object[] args) {
            if(OnLabel!=null && args[0] is string) OnLabel((string)args[0]);
        }
        public static void BeginArea(params object[] args) {}
        public static void EndArea() {}
        public static void BeginHorizontal(params object[] args) {}
        public static void EndHorizontal() {}
        public static void BeginVertical(params object[] args) {}
        public static void EndVertical() {}
        public static Vector2 BeginScrollView(params object[] args) {return Vector2.zero;}
        public static void EndScrollView() {}
        public static void Space(float n) {}
        public static bool Toggle(params object[] args) {return (bool)args[0];}
        public static bool Button(params object[] args) {
            if(!GUI.enabled || Click==null || !Click.Equals(args[0])) return false;
            Click=null; return true;
        }
        public static string TextField(params object[] args) {return (string)args[0];}
        public static GUILayoutOption Width(float f) {return null;}
        public static GUILayoutOption Height(float f) {return null;}
        public static GUILayoutOption ExpandHeight(bool b) {return null;}
        public static GUILayoutOption ExpandWidth(bool b) {return null;}
    }
}
