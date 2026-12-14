using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Converteix el rescat d'un sol pont en una ruta de rescat: allunya l'illa de l'animal atrapat, hi posa illetes pel mig
// i fa que calgui unir-les amb ponts de teranyina, una darrere l'altra (RescueRoute). Una zona amb ponts curts evita
// que un sol pont llarg se les salti. També actualitza els diàlegs de la Laia i la missió.
// Menú: Tools > TFG > Ruta de rescat amb illetes
public static class RescueRouteBuilder
{
    private const string MissionID = "conectar_plataformas";
    private const int IsletCount = 2;          // Illetes entre l'illa de l'animal i l'illa gran
    private const float ExtraDistance = 30f;   // Quant s'allunya l'illa de l'animal (metres)
    private const float IsletWidth = 9.5f;     // Amplada de cada illeta (metres)
    private const float ZigZag = 6f;           // Les illetes s'aparten a un costat i a l'altre de la línia recta
    private const float MaxBridgeLength = 20f; // Dins la zona, cap pont no pot saltar-se una illeta

    [MenuItem("Tools/TFG/Ruta de rescat amb illetes")]
    public static void BuildFromMenu()
    {
        RescueRoute route = Build(out string message);
        if (route != null) Selection.activeGameObject = route.gameObject;
        EditorUtility.DisplayDialog("Ruta de rescat", message + (route != null ? "\n\nDesa l'escena (Ctrl+S)." : ""), "D'acord");
    }

    // Per fer-ho des de la línia d'ordres: Unity -batchmode -quit -executeMethod RescueRouteBuilder.BuildFromCommandLine
    public static void BuildFromCommandLine()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Joc.unity");
        RescueRoute route = Build(out string message);
        Debug.Log("[Ruta de rescat] " + message);
        if (route == null) return;
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        AssetDatabase.SaveAssets();
    }

    public static RescueRoute Build(out string message)
    {
        if (Object.FindAnyObjectByType<RescueRoute>(FindObjectsInactive.Include) != null)
        {
            message = "Ja hi ha una ruta de rescat a l'escena.";
            return null;
        }

        PlatformLinkTrigger trigger = null;
        foreach (PlatformLinkTrigger candidate in Object.FindObjectsByType<PlatformLinkTrigger>(FindObjectsInactive.Include))
            if (candidate.MissionID == MissionID) trigger = candidate;
        MissionNPC npc = null;
        foreach (MissionNPC candidate in Object.FindObjectsByType<MissionNPC>(FindObjectsInactive.Include))
            if (candidate.missionToGive != null && candidate.missionToGive.missionID == MissionID) npc = candidate;

        if (trigger == null || trigger.RescuedAnimal == null || npc == null)
        {
            message = $"No s'ha trobat el rescat d'un sol pont (PlatformLinkTrigger de la missió «{MissionID}», amb l'animal) o l'NPC que el demana.";
            return null;
        }

        Physics.SyncTransforms();
        Transform animal = trigger.RescuedAnimal;
        Collider trappedIsland = GroundUnder(animal.position);
        Collider mainIsland = GroundUnder(npc.transform.position);
        if (trappedIsland == null || mainIsland == null || trappedIsland == mainIsland)
        {
            message = "No s'ha trobat l'illa de l'animal atrapat o la de l'NPC.";
            return null;
        }
        if (trappedIsland.GetComponentInChildren<MissionNPC>() != null || animal.IsChildOf(trappedIsland.transform))
        {
            message = "L'illa de l'animal té fills (l'animal o un NPC): treu-los de l'illa abans de fer la ruta.";
            return null;
        }

        Transform parent = trappedIsland.transform.parent;
        Vector3 away = Flat(trappedIsland.bounds.center - npc.transform.position).normalized; // De l'illa gran cap a la de l'animal

        // 1. L'illa de l'animal (i l'animal) s'allunyen
        Undo.RecordObject(trappedIsland.transform, "Ruta de rescat");
        Undo.RecordObject(animal, "Ruta de rescat");
        trappedIsland.transform.position += away * ExtraDistance;
        animal.position += away * ExtraDistance;
        Physics.SyncTransforms();

        Vector3 mainEdge = EdgeToward(mainIsland, npc.transform.position, animal.position);
        Vector3 trappedEdge = EdgeToward(trappedIsland, animal.position, npc.transform.position);

        // 2. Les illetes, entre l'illa de l'animal i la gran, una a cada costat de la línia recta i a altures diferents
        Vector3 side = Vector3.Cross(Vector3.up, away).normalized;
        float scale = IsletWidth / Mathf.Max(trappedIsland.bounds.size.x, trappedIsland.bounds.size.z);
        List<Collider> platforms = new List<Collider> { trappedIsland };
        List<Vector3> tops = new List<Vector3> { animal.position };
        for (int i = 1; i <= IsletCount; i++)
        {
            float t = (float)i / (IsletCount + 1);
            Vector3 top = Vector3.Lerp(trappedEdge, mainEdge, t) + side * (i % 2 == 1 ? ZigZag : -ZigZag);
            top.y = Mathf.Lerp(trappedEdge.y, mainEdge.y, t) + (i % 2 == 1 ? 1.5f : -1f);
            Collider islet = CreateIslet(trappedIsland, parent, "Illeta " + i, top, scale, 40f + 110f * i);
            platforms.Add(islet);
            tops.Add(top);
        }
        platforms.Add(mainIsland);
        tops.Add(npc.transform.position);

        // 3. L'objecte de la ruta: un punt a cada buit (per a la fletxa) i el lloc segur, al costat de la Laia
        GameObject routeObject = new GameObject("RutaRescat");
        Undo.RegisterCreatedObjectUndo(routeObject, "Ruta de rescat");
        routeObject.transform.SetParent(parent, false);
        routeObject.transform.position = animal.position;

        Transform[] gaps = new Transform[platforms.Count - 1];
        for (int i = 0; i < gaps.Length; i++)
        {
            Vector3 a = EdgeToward(platforms[i], tops[i], tops[i + 1]);
            Vector3 b = EdgeToward(platforms[i + 1], tops[i + 1], tops[i]);
            gaps[i] = NewPoint("Buit " + (i + 1), routeObject.transform, (a + b) * 0.5f + Vector3.up);
        }
        // El lloc segur és a tocar de la Laia: l'animal s'hi atura al costat i la mira
        Vector3 safe = npc.transform.position + Flat(mainEdge - npc.transform.position).normalized * 2.5f;
        Collider safeGround = GroundUnder(safe);
        if (safeGround != null && safeGround.Raycast(new Ray(safe + Vector3.up * 10f, Vector3.down), out RaycastHit safeHit, 30f)) safe = safeHit.point;
        Transform safePoint = NewPoint("Lloc segur", routeObject.transform, safe);

        RescueRoute route = Undo.AddComponent<RescueRoute>(routeObject);
        SerializedObject routeData = new SerializedObject(route);
        SerializedObject oldData = new SerializedObject(trigger);
        routeData.FindProperty("missionID").stringValue = MissionID;
        SetArray(routeData.FindProperty("platforms"), platforms.ConvertAll(p => (Object)p));
        SetArray(routeData.FindProperty("gapMarkers"), new List<Object>(gaps));
        routeData.FindProperty("rescuedAnimal").objectReferenceValue = animal;
        routeData.FindProperty("safePoint").objectReferenceValue = safePoint;
        foreach (string field in new[] { "walkSpeed", "hopHeight", "stepLength", "facingOffset", "stopNearNPCDistance" })
            routeData.FindProperty(field).floatValue = oldData.FindProperty(field).floatValue;
        routeData.ApplyModifiedProperties();

        // 4. Zona de ponts curts: des d'una mica dins de l'illa gran fins a passada l'illa de l'animal
        CreateShortBridgeZone(parent, mainEdge, trappedEdge, away);

        // 5. La zona antiga d'un sol pont ja no cal
        Undo.DestroyObjectImmediate(trigger.gameObject);

        // 6. La Laia explica que cal unir les illetes, i la missió demana un pont per buit
        ApplyRouteTexts(npc);

        MissionData mission = npc.missionToGive;
        Undo.RecordObject(mission, "Ruta de rescat");
        mission.requiredAmount = gaps.Length;
        mission.objective = "Uneix les illetes amb ponts fins a l'animal atrapat";
        mission.description = "El jugador ha d'unir amb ponts de teranyina, una darrere l'altra, les illetes que porten fins a l'animal atrapat perquè pugui tornar caminant.";
        EditorUtility.SetDirty(mission);
        AssetDatabase.SaveAssetIfDirty(mission);

        // L'herba també creix a les illetes
        GrassField grass = Object.FindAnyObjectByType<GrassField>();
        if (grass != null) grass.Generate();

        EditorSceneManager.MarkSceneDirty(routeObject.scene);
        message = $"S'ha allunyat {ExtraDistance:0} m l'illa de l'animal i s'hi han posat {IsletCount} illetes pel mig: " +
                  $"cal fer {gaps.Length} ponts, un per buit. Dins la zona, els ponts fan com a molt {MaxBridgeLength:0} m.";
        return route;
    }

    // Zona on els ponts fan com a molt MaxBridgeLength: des de 12 m dins la terra («nearEdge») fins a 15 m més enllà de «farEdge»
    internal static BridgeLimitZone CreateShortBridgeZone(Transform parent, Vector3 nearEdge, Vector3 farEdge, Vector3 away)
    {
        float length = Flat(farEdge - nearEdge).magnitude;
        GameObject zone = new GameObject("Zona de ponts curts");
        Undo.RegisterCreatedObjectUndo(zone, "Ruta de rescat");
        zone.transform.SetParent(parent, false);
        zone.transform.SetPositionAndRotation(nearEdge + away * ((length + 3f) * 0.5f) + Vector3.up * 5f, Quaternion.LookRotation(away));
        BoxCollider box = zone.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.size = new Vector3(60f, 70f, length + 27f);
        BridgeLimitZone limit = zone.AddComponent<BridgeLimitZone>();
        SerializedObject limitData = new SerializedObject(limit);
        limitData.FindProperty("maxBridges").intValue = 0;
        limitData.FindProperty("maxBridgeLength").floatValue = MaxBridgeLength;
        limitData.FindProperty("notice").stringValue = $"Aquí els ponts de teranyina fan com a molt {MaxBridgeLength:0} metres: uneix les illetes una a una.";
        limitData.ApplyModifiedProperties();
        return limit;
    }

    // La Laia explica que el seu germà és lluny i que cal unir les illetes
    internal static void ApplyRouteTexts(MissionNPC npc)
    {
        Undo.RecordObject(npc, "Ruta de rescat");
        npc.dialegInicial = "Ajuda! El meu germà s'ha quedat atrapat a l'illa del fons.\n" +
                            "És massa lluny per a un sol pont, però pel mig hi ha unes illetes. Uneix-les amb ponts de teranyina, una darrere l'altra, i podrà tornar caminant!";
        npc.dialegEnProgres = "Encara falten ponts! Uneix les illetes, una darrere l'altra, fins a l'illa del meu germà.";
        npc.dialegCompletat = "Gràcies! Ja torna cap aquí, sa i estalvi!";
        PrefabUtility.RecordPrefabInstancePropertyModifications(npc);
    }

    // Omple el component RescueRoute: plataformes en ordre, un punt per buit, l'animal i el lloc segur
    internal static void SetupRoute(RescueRoute route, string missionID, List<Collider> platforms, Transform[] gaps, Transform animal, Transform safePoint)
    {
        SerializedObject routeData = new SerializedObject(route);
        routeData.FindProperty("missionID").stringValue = missionID;
        SetArray(routeData.FindProperty("platforms"), platforms.ConvertAll(p => (Object)p));
        SetArray(routeData.FindProperty("gapMarkers"), new List<Object>(gaps));
        routeData.FindProperty("rescuedAnimal").objectReferenceValue = animal;
        routeData.FindProperty("safePoint").objectReferenceValue = safePoint;
        routeData.ApplyModifiedProperties();
    }

    // Una còpia petita de l'illa, amb el centre de dalt a «top» i girada perquè no sembli igual
    private static Collider CreateIslet(Collider source, Transform parent, string name, Vector3 top, float scale, float yaw)
    {
        GameObject islet = Object.Instantiate(source.gameObject, parent);
        Undo.RegisterCreatedObjectUndo(islet, "Ruta de rescat");
        islet.name = name;
        islet.transform.localScale = source.transform.localScale * scale;
        islet.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * source.transform.rotation;
        islet.transform.position = top;
        Physics.SyncTransforms();

        // El centre de la caixa sobre el punt, i la part de dalt a l'altura que toca
        Collider collider = islet.GetComponent<Collider>();
        Vector3 offset = Flat(collider.bounds.center - islet.transform.position);
        islet.transform.position -= offset;
        Physics.SyncTransforms();
        if (collider.Raycast(new Ray(new Vector3(top.x, collider.bounds.max.y + 5f, top.z), Vector3.down), out RaycastHit hit, collider.bounds.size.y + 10f))
        {
            islet.transform.position += Vector3.up * (top.y - hit.point.y);
            Physics.SyncTransforms();
        }
        return collider;
    }

    // L'últim punt de la plataforma, anant de «from» cap a «toward»: la vora per on s'hi pot lligar un pont
    internal static Vector3 EdgeToward(Collider platform, Vector3 from, Vector3 toward)
    {
        Vector3 direction = Flat(toward - from).normalized;
        Vector3 last = from;
        for (float d = 0f; d < 80f; d += 0.25f)
        {
            Vector3 point = from + direction * d;
            if (!platform.Raycast(new Ray(new Vector3(point.x, platform.bounds.max.y + 5f, point.z), Vector3.down), out RaycastHit hit, platform.bounds.size.y + 10f))
                break;
            last = hit.point;
        }
        return last;
    }

    // El terra sota un punt (les illes són de les capes Walkable o Climbing; així no es toquen els NPCs)
    private static Collider GroundUnder(Vector3 point)
    {
        int ground = LayerMask.GetMask("Walkable", "Climbing");
        return Physics.Raycast(point + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 30f, ground, QueryTriggerInteraction.Ignore)
            ? hit.collider : null;
    }

    internal static Transform NewPoint(string name, Transform parent, Vector3 position)
    {
        GameObject point = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(point, "Ruta de rescat");
        point.transform.SetParent(parent, false);
        point.transform.position = position;
        return point.transform;
    }

    private static void SetArray(SerializedProperty array, List<Object> values)
    {
        array.arraySize = values.Count;
        for (int i = 0; i < values.Count; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    private static Vector3 Flat(Vector3 vector)
    {
        vector.y = 0f;
        return vector;
    }
}
