using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Crea la història del joc (Assets/Resources/Historia.asset) amb els textos per defecte i un nom per a cada marieta.
// Es fa servir des del menú de Unity: Tools > TFG > Crear la història. Si ja existeix, no la toca: només la selecciona
public static class StoryBuilder
{
    private const string AssetPath = "Assets/Resources/Historia.asset";
    private const string GuideMissionID = "Palanca"; // La marieta de la palanca és la més propera a on comença l'aranya

    // El nom de la marieta que dona cada missió (per l'identificador de la missió)
    private static readonly Dictionary<string, string> Names = new Dictionary<string, string>
    {
        { "Palanca", "Àvia Marieta" },
        { "CollectItems", "Pol" },
        { "conectar_plataformas", "Laia" },
        { "Cursa_vertical", "Max" },
        { "Cursa_aeria", "Bruna" },
        { "PresurePlate", "Nil" },
    };

    [MenuItem("Tools/TFG/Crear la història")]
    public static void Create()
    {
        StoryData story = AssetDatabase.LoadAssetAtPath<StoryData>(AssetPath);
        if (story == null) story = CreateDefault();
        Selection.activeObject = story;
        EditorGUIUtility.PingObject(story);
    }

    public static StoryData CreateDefault()
    {
        StoryData story = ScriptableObject.CreateInstance<StoryData>();
        story.guideMission = FindMission(GuideMissionID);
        foreach (KeyValuePair<string, string> pair in Names)
        {
            MissionData mission = FindMission(pair.Key);
            if (mission != null) story.characters.Add(new StoryData.Character { mission = mission, name = pair.Value });
        }

        if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
        AssetDatabase.CreateAsset(story, AssetPath);
        AssetDatabase.SaveAssets();
        Debug.Log("[Crear la història] Creada a " + AssetPath);
        return story;
    }

    private static MissionData FindMission(string missionID)
    {
        foreach (string guid in AssetDatabase.FindAssets("t:MissionData"))
        {
            MissionData mission = AssetDatabase.LoadAssetAtPath<MissionData>(AssetDatabase.GUIDToAssetPath(guid));
            if (mission != null && mission.missionID == missionID) return mission;
        }
        Debug.LogWarning("[Crear la història] No trobo la missió " + missionID);
        return null;
    }
}
