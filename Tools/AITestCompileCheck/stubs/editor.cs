namespace UnityEditor {
 public static class Undo { public static void RecordObject(UnityEngine.Object o, string n){} }
 public static class AssetDatabase { public static string[] FindAssets(string f)=>new string[0]; public static string[] FindAssets(string f, string[] d)=>new string[0]; public static string GUIDToAssetPath(string g)=>""; public static T LoadAssetAtPath<T>(string p) where T:UnityEngine.Object=>null; public static void SaveAssets(){} public static void Refresh(){} }
 public static class EditorUtility { public static void SetDirty(UnityEngine.Object o){} public static void RevealInFinder(string p){} public static bool DisplayDialog(string a,string b,string c)=>true; }
 public class MenuItem : System.Attribute { public int priority; public MenuItem(string p){} public MenuItem(string p, bool v){} public MenuItem(string p, bool v, int pr){} }
 public class InitializeOnLoadAttribute : System.Attribute {}
 public enum PlayModeStateChange { EnteredEditMode, ExitingEditMode, EnteredPlayMode, ExitingPlayMode }
 public static class EditorApplication { public static bool isPlaying; public static bool isPlayingOrWillChangePlaymode; public static event System.Action<PlayModeStateChange> playModeStateChanged; public static System.Action update; public static void Exit(int c){} public static void EnterPlaymode(){} public static void ExitPlaymode(){} }
 public static class SessionState { public static void SetBool(string k,bool v){} public static bool GetBool(string k,bool d)=>d; public static void SetString(string k,string v){} public static string GetString(string k,string d)=>d; public static void EraseBool(string k){} public static void EraseString(string k){} }
 public static class EditorPrefs { public static void SetString(string k,string v){} public static string GetString(string k,string d="")=>d; }
 public static class EditorBuildSettings { public static EditorBuildSettingsScene[] scenes = new EditorBuildSettingsScene[0]; }
 public class EditorBuildSettingsScene { public string path; public bool enabled; }
}
namespace UnityEditor.SceneManagement { public static class EditorSceneManager { public static UnityEngine.SceneManagement.Scene OpenScene(string p)=>default; public static bool SaveCurrentModifiedScenesIfUserWantsTo()=>true; } }
