using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Eina de l'editor: posa a l'escena oberta el terreny de l'illa desat al model de Blender (Assets/Assets/Illa_terreny.fbx).
// Només canvia la malla del terreny (la que es veu i la del col·lisionador) i reparteix els materials pel nom que tenen
// a Blender: Gespa, Sorra i Terra. Els arbres, les missions i el mar no es mouen. Es pot desfer amb Ctrl+Z.
// Si es canvia el model: s'exporta de Blender a sobre del mateix FBX i es torna a fer servir aquesta opció.
// Menú: Tools > TFG > Posar el terreny de Blender
public static class TerrainImporter
{
    private const string ModelPath = "Assets/Assets/Illa_terreny.fbx";
    private const string SandPath = "Assets/Mon/Sorra.mat";
    private const string TerrainName = "Illa";

    [MenuItem("Tools/TFG/Posar el terreny de Blender")]
    public static void PlaceFromMenu()
    {
        bool ok = Place(out string summary);
        EditorUtility.DisplayDialog("Terreny de l'illa", ok ? summary + "\n\nDesa l'escena (Ctrl+S)." : summary, "D'acord");
    }

    public static bool Place(out string summary)
    {
        if (Application.isPlaying)
        {
            summary = "Atura el joc abans de canviar el terreny.";
            return false;
        }

        GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
        MeshFilter source = model != null ? model.GetComponentInChildren<MeshFilter>() : null;
        if (source == null || source.sharedMesh == null)
        {
            summary = "No s'ha trobat el model del terreny: " + ModelPath + ".";
            return false;
        }

        MeshCollider ground = FindTerrain();
        if (ground == null)
        {
            summary = "Aquesta escena no té el terreny de l'illa. Obre l'escena Illa.";
            return false;
        }

        MeshFilter filter = ground.GetComponent<MeshFilter>();
        MeshRenderer renderer = ground.GetComponent<MeshRenderer>();
        Material[] materials = MatchMaterials(source.GetComponent<MeshRenderer>().sharedMaterials, renderer.sharedMaterials, out string missing);
        if (materials == null)
        {
            summary = "No se sap quin material va a «" + missing + "». A Blender, els materials s'han de dir Gespa, Sorra i Terra.";
            return false;
        }

        Undo.SetCurrentGroupName("Terreny de Blender");
        Undo.RecordObject(ground.transform, "Terreny de Blender");
        Undo.RecordObject(filter, "Terreny de Blender");
        Undo.RecordObject(renderer, "Terreny de Blender");
        Undo.RecordObject(ground, "Terreny de Blender");

        // Blender té l'eix Z cap amunt i exporta en centímetres: el gir i l'escala que ho arreglen són al model
        ground.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
        ground.transform.localScale = source.transform.lossyScale;
        // La mateixa malla per veure-la i per tocar-la: GrassField ho necessita per saber on hi ha gespa
        filter.sharedMesh = source.sharedMesh;
        ground.sharedMesh = source.sharedMesh;
        renderer.sharedMaterials = materials;
        Physics.SyncTransforms();

        GrassField grass = Object.FindAnyObjectByType<GrassField>();
        if (grass != null) grass.Generate();

        EditorSceneManager.MarkSceneDirty(ground.gameObject.scene);
        summary = $"Terreny de Blender posat a l'escena: {source.sharedMesh.triangles.Length / 3} triangles.";
        return true;
    }

    // El terreny és l'objecte «Illa» que té una malla, i no cap altre que es digui igual
    private static MeshCollider FindTerrain()
    {
        foreach (MeshCollider candidate in Object.FindObjectsByType<MeshCollider>())
        {
            if (candidate.name == TerrainName && candidate.GetComponent<MeshFilter>() != null && candidate.GetComponent<MeshRenderer>() != null) return candidate;
        }
        return null;
    }

    // Els materials del joc, en l'ordre en què els fa servir el model. La gespa ha de ser la mateixa on GrassField fa créixer l'herba
    private static Material[] MatchMaterials(Material[] wanted, Material[] current, out string missing)
    {
        missing = null;
        Material sand = AssetDatabase.LoadAssetAtPath<Material>(SandPath);
        GrassField field = Object.FindAnyObjectByType<GrassField>();
        List<Material> grounds = field != null ? field.grassMaterials : new List<Material>();

        Material grass = null, dirt = null;
        foreach (Material material in current)
        {
            if (material == null || material == sand) continue;
            if (grounds.Contains(material)) grass = material;
            else dirt = material;
        }

        Material[] result = new Material[wanted.Length];
        for (int i = 0; i < wanted.Length; i++)
        {
            string name = wanted[i] != null ? wanted[i].name : "(sense material)";
            if (name.StartsWith("Gespa")) result[i] = grass;
            else if (name.StartsWith("Sorra")) result[i] = sand;
            else if (name.StartsWith("Terra")) result[i] = dirt;

            if (result[i] == null)
            {
                missing = name;
                return null;
            }
        }
        return result;
    }
}
