using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Eina de l'editor: fa que els arbres de l'illa toquin a terra. El tronc dels models és arrodonit per sota, i si només
// s'hi clava el centre, la vora queda a l'aire. Aquí cada arbre baixa (o puja) fins que tota la vora de sota és dins del
// terreny, també si fa pendent. El que hi ha a sobre d'un arbre (la meta de la cursa, un cub) es mou amb ell, i els
// cèrcols, que són a l'aire entre les copes, es mouen amb l'arbre més proper: així no els toca cap branca.
// Es pot repetir si es canvia el terreny, i es pot desfer amb Ctrl+Z.
// Menú: Tools > TFG > Arrelar els arbres
public static class TreeRooter
{
    private const float BaseHeight = 0.025f; // La vora de sota del tronc: els vèrtexs d'aquesta part de l'alçada de l'arbre
    private const float Depth = 0.15f;       // Quant queda clavada la vora, com a mínim (m)
    private const float OnTopDistance = 3f;  // Un objecte és a sobre d'un arbre si el té just a sota, com a molt a aquesta distància (m)

    private const float RingClearance = 4f;  // Un cèrcol no té res a tocar en aquest radi (m)

    private static readonly string[] Models = { "Assets/Assets/Tree.fbx", "Assets/Assets/Tree2.fbx" };

    [MenuItem("Tools/TFG/Arrelar els arbres")]
    public static void RootFromMenu()
    {
        bool ok = RootAll(out string summary);
        EditorUtility.DisplayDialog("Arbres de l'illa", ok ? summary + "\n\nDesa l'escena (Ctrl+S)." : summary, "D'acord");
    }

    public static bool RootAll(out string summary)
    {
        if (Application.isPlaying)
        {
            summary = "Atura el joc abans de moure els arbres.";
            return false;
        }

        Collider ground = TerrainImporter.FindTerrain();
        if (ground == null)
        {
            summary = "Aquesta escena no té el terreny de l'illa. Obre l'escena Illa.";
            return false;
        }

        Physics.SyncTransforms();
        List<Transform> trees = FindTrees();
        Dictionary<Transform, Transform> attached = FindAttachedObjects(trees); // Abans de moure res

        Undo.SetCurrentGroupName("Arrelar els arbres");
        int moved = 0;
        foreach (Transform tree in trees)
        {
            float offset = GroundOffset(tree, ground);
            if (Mathf.Abs(offset) < 0.01f) continue;

            Undo.RecordObject(tree, "Arrelar els arbres");
            tree.position += Vector3.up * offset;
            foreach (KeyValuePair<Transform, Transform> pair in attached)
            {
                if (pair.Value != tree) continue;
                Undo.RecordObject(pair.Key, "Arrelar els arbres");
                pair.Key.position += Vector3.up * offset;
            }
            moved++;
        }
        Physics.SyncTransforms();

        if (moved > 0)
        {
            GrassField grass = Object.FindAnyObjectByType<GrassField>();
            if (grass != null) grass.Generate();
            EditorSceneManager.MarkSceneDirty(ground.gameObject.scene);
        }
        summary = moved > 0 ? $"S'han mogut {moved} arbres de {trees.Count}: ara tots toquen a terra." : $"Els {trees.Count} arbres ja tocaven a terra.";
        return true;
    }

    // Quant s'ha de moure l'arbre (cap amunt és positiu) perquè el punt més alt de la vora de sota quedi clavat a terra
    public static float GroundOffset(Transform tree, Collider ground)
    {
        Vector3[] vertices = tree.GetComponent<MeshFilter>().sharedMesh.vertices;
        float lowest = float.MaxValue, highest = float.MinValue;
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i] = tree.TransformPoint(vertices[i]);
            lowest = Mathf.Min(lowest, vertices[i].y);
            highest = Mathf.Max(highest, vertices[i].y);
        }

        float limit = lowest + (highest - lowest) * BaseHeight;
        float gap = float.MinValue;
        foreach (Vector3 vertex in vertices)
        {
            if (vertex.y > limit) continue;
            Ray down = new Ray(new Vector3(vertex.x, 300f, vertex.z), Vector3.down);
            if (ground.Raycast(down, out RaycastHit hit, 600f)) gap = Mathf.Max(gap, vertex.y - hit.point.y);
        }
        return gap > float.MinValue ? -gap - Depth : 0f;
    }

    private static List<Transform> FindTrees()
    {
        var trees = new List<Transform>();
        foreach (MeshFilter filter in Object.FindObjectsByType<MeshFilter>())
        {
            if (!PrefabUtility.IsOutermostPrefabInstanceRoot(filter.gameObject)) continue;
            if (System.Array.IndexOf(Models, PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(filter.gameObject)) >= 0) trees.Add(filter.transform);
        }
        return trees;
    }

    // Els objectes de les missions que s'han de moure amb un arbre, i amb quin: els que hi són a sobre i els cèrcols
    private static Dictionary<Transform, Transform> FindAttachedObjects(List<Transform> trees)
    {
        var found = new Dictionary<Transform, Transform>();
        var candidates = new List<Transform>();
        foreach (MissionCollectible item in Object.FindObjectsByType<MissionCollectible>(FindObjectsInactive.Include)) candidates.Add(item.transform);
        foreach (TimeTrialChallenge goal in Object.FindObjectsByType<TimeTrialChallenge>(FindObjectsInactive.Include)) candidates.Add(goal.transform);

        foreach (Transform candidate in candidates)
        {
            if (Physics.Raycast(candidate.position, Vector3.down, out RaycastHit hit, OnTopDistance, LayerMask.GetMask("Climbing"), QueryTriggerInteraction.Ignore))
            {
                foreach (Transform tree in trees)
                    if (hit.transform.IsChildOf(tree)) found[candidate] = tree;
            }
            else if (!Physics.CheckSphere(candidate.position, RingClearance, LayerMask.GetMask("Walkable", "Climbing"), QueryTriggerInteraction.Ignore))
            {
                Transform nearest = Nearest(trees, candidate.position);
                if (nearest != null) found[candidate] = nearest;
            }
        }
        return found;
    }

    // L'arbre més proper, sense comptar l'alçada
    private static Transform Nearest(List<Transform> trees, Vector3 point)
    {
        Transform nearest = null;
        float best = float.MaxValue;
        foreach (Transform tree in trees)
        {
            Vector3 gap = tree.position - point;
            gap.y = 0f;
            if (gap.sqrMagnitude >= best) continue;
            best = gap.sqrMagnitude;
            nearest = tree;
        }
        return nearest;
    }
}
