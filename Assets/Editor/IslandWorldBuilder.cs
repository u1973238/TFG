using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Crea l'escena «Illa»: una illa al mig del mar amb tots els sistemes de l'escena Joc (l'aranya, la càmera, els menús,
// les missions, la història...) i un món nou: un terreny low poly amb platges, el mar amb ones, arbres per balancejar-se
// i les sis missions repartides per l'illa, amb els mateixos NPCs. L'escena Joc no es toca: se'n fa una còpia.
// Menú: Tools > TFG > Crear el món de l'illa
public static class IslandWorldBuilder
{
    private const string SourceScene = "Assets/Scenes/Joc.unity";
    private const string ScenePath = "Assets/Scenes/Illa.unity";
    private const string AssetFolder = "Assets/Mon";
    private const int Seed = 1234;

    private static readonly string[] OldWorld = { "Map", "Island", "Tree2" };

    [MenuItem("Tools/TFG/Crear el món de l'illa")]
    public static void BuildFromMenu()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null &&
            !EditorUtility.DisplayDialog("Món de l'illa", "Ja hi ha l'escena Illa. La vols tornar a crear? Es perdran els canvis que hi hagis fet.", "Sí, torna-la a crear", "No"))
            return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        string message = Build();
        EditorUtility.DisplayDialog("Món de l'illa", message, "D'acord");
    }

    // Per fer-ho des de la línia d'ordres: Unity -batchmode -quit -executeMethod IslandWorldBuilder.BuildFromCommandLine
    public static void BuildFromCommandLine()
    {
        Debug.Log("[Món de l'illa] " + Build());
    }

    public static string Build()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScene) == null) return "No s'ha trobat l'escena " + SourceScene + ".";

        // 1. L'escena nova és una còpia de Joc: així té tots els sistemes ja configurats
        AssetDatabase.DeleteAsset(ScenePath);
        if (!AssetDatabase.CopyAsset(SourceScene, ScenePath)) return "No s'ha pogut copiar l'escena Joc.";
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        Physics.SyncTransforms();

        World world = new World(scene);
        if (world.Error != null) return world.Error;

        world.MeasureOldHeights();
        world.RemoveOldWorld();
        world.CreateAssets();
        world.CreateTerrain();
        world.CreateSea();
        world.CreateTrees();
        world.CreateRocks();
        world.PlaceQuests();
        world.Finish();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();

        // A la llista d'escenes del joc: sense això, «Menú principal» (que torna a carregar l'escena) no funcionaria
        var buildScenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        if (!buildScenes.Exists(s => s.path == ScenePath))
        {
            buildScenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = buildScenes.ToArray();
        }

        return $"S'ha creat l'escena Illa ({ScenePath}): una illa de {IslandShape.Radius * 2f:0} m al mig del mar, amb {world.TreeCount} arbres, " +
               "les sis missions i els seus NPCs. Els models i materials nous són a " + AssetFolder + ". L'escena s'ha afegit a la llista d'escenes del joc.";
    }

    // --- La forma de l'illa ---

    // L'illa és un camp d'alçades: una plana a uns 3 m sobre el mar amb turons, i la costa baixa en platja fins a l'aigua.
    // La costa no és un cercle: el radi canvia amb l'angle (soroll de Perlin sobre el cercle, perquè tanqui bé)
    private static class IslandShape
    {
        public const float Radius = 108f;
        public static readonly List<Vector4> Clearings = new List<Vector4>(); // x, z, radi, alçada: llocs plans per a les missions
        public static readonly List<Vector4> Hills = new List<Vector4>();     // x, z, radi, alçada

        public static float CoastRadius(float angle)
        {
            float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
            float a = Mathf.PerlinNoise(c * 1.2f + 11.7f, s * 1.2f + 3.1f) * 2f - 1f;
            float b = Mathf.PerlinNoise(c * 2.8f + 5.3f, s * 2.8f + 8.9f) * 2f - 1f;
            return Radius + 15f * a + 6f * b;
        }

        public static float Coast(float x, float z) => Mathf.Sqrt(x * x + z * z) / CoastRadius(Mathf.Atan2(z, x));

        public static float Height(float x, float z)
        {
            float u = Coast(x, z);

            // Interior: plana a 3 m amb turons suaus de soroll (menys a prop de la costa) i els turons triats
            float inland = 3f + Mathf.Max(0f, Fbm(x / 65f + 37.1f, z / 65f + 12.4f) - 0.45f) * 16f * Smooth(1f - (u - 0.45f) / 0.35f);
            foreach (Vector4 hill in Hills)
            {
                float t = Mathf.Clamp01(Distance(x, z, hill) / hill.z);
                inland += hill.w * (1f - t * t) * (1f - t * t);
            }
            foreach (Vector4 clearing in Clearings)
            {
                float weight = Smooth((clearing.z - Distance(x, z, clearing)) / (clearing.z * 0.4f));
                inland = Mathf.Lerp(inland, clearing.w, weight);
            }

            // Costa: baixa cap a la platja, la platja entra a l'aigua i el fons baixa
            if (u < 0.80f) return inland;
            if (u < 0.93f) return Mathf.Lerp(inland, 1f, Smooth((u - 0.80f) / 0.13f));
            if (u < 1.03f) return Mathf.Lerp(1f, -0.8f, (u - 0.93f) / 0.10f);
            return Mathf.Lerp(-0.8f, -14f, Mathf.Clamp01((u - 1.03f) / 0.22f));
        }

        private static float Distance(float x, float z, Vector4 point) => Mathf.Sqrt((x - point.x) * (x - point.x) + (z - point.y) * (z - point.y));

        private static float Fbm(float x, float z)
        {
            return (Mathf.PerlinNoise(x, z) + 0.5f * Mathf.PerlinNoise(x * 2f + 5.2f, z * 2f + 1.3f) + 0.25f * Mathf.PerlinNoise(x * 4f + 9.7f, z * 4f + 3.4f)) / 1.75f;
        }

        public static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        // Un punt de l'illa donat per l'angle (graus, des de l'est en sentit antihorari) i la fracció del radi de la costa
        public static Vector3 At(float angleDegrees, float fraction)
        {
            float angle = angleDegrees * Mathf.Deg2Rad;
            float radius = CoastRadius(angle) * fraction;
            return new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        }

        public static Vector3 Direction(float angleDegrees)
        {
            float angle = angleDegrees * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        }
    }

    // --- El món ---

    private class World
    {
        public string Error;
        public int TreeCount;

        private readonly Scene scene;
        private readonly System.Random random = new System.Random(Seed);
        private readonly Dictionary<Transform, float> heightAbove = new Dictionary<Transform, float>();
        private Transform root;
        private Collider terrain;
        private Material grassMaterial, dirtMaterial, sandMaterial, waterMaterial;
        private readonly List<GameObject> trees = new List<GameObject>();
        private GameObject worldTree;
        private readonly List<GameObject> forest = new List<GameObject>();
        private Transform seaStackTop;

        // Els objectes de les missions de l'escena Joc que es fan servir
        private Transform leverGroup, plateGroup, collectGroup, connectGroup, raceGroup, ringGroup;
        private MissionNPC guideNpc, plateNpc, polNpc, laiaNpc, maxNpc, brunaNpc;
        private Transform trappedAnimal;
        private readonly List<MissionCollectible> cubes = new List<MissionCollectible>();
        private readonly List<MissionCollectible> rings = new List<MissionCollectible>();
        private TimeTrialChallenge raceGoal;
        private Transform player;
        private Collider oldGround;
        private Material[] islandMaterials = new Material[0];

        // Llocs de l'illa
        private Vector3 spawn, guide, plateCentre, pol, laia, treeSpot, bruna, hillTop;
        private const float LaiaAngle = 128f;
        private static readonly float[] ForestAngles = { -30f, 5f, 40f, 75f, 110f, 175f, 210f }; // Al voltant de l'arbre gran (graus)
        private const float ForestRadius = 50f;
        private const float WorldTreeScale = 18f; // L'arbre gran fa unes 18 vegades el model: uns 100 m
        private const int ExtraTrees = 32;        // Com a molt, arbres repartits per l'illa a més del bosc
        private const float TreeSpacing = 26f;    // Distància mínima entre arbres (m)

        private static Vector3 ArcDirection(float degrees) => new Vector3(Mathf.Cos(degrees * Mathf.Deg2Rad), 0f, Mathf.Sin(degrees * Mathf.Deg2Rad));

        public World(Scene scene)
        {
            this.scene = scene;
            foreach (GameObject candidate in scene.GetRootGameObjects())
            {
                switch (candidate.name)
                {
                    case "LeverQuest": leverGroup = candidate.transform; break;
                    case "PresurePlateQuest": plateGroup = candidate.transform; break;
                    case "CollectQuest": collectGroup = candidate.transform; break;
                    case "ConnectQuest": connectGroup = candidate.transform; break;
                    case "CursaQuest": raceGroup = candidate.transform; break;
                    case "CircuitAeriQuest": ringGroup = candidate.transform; break;
                    case "Island":
                        oldGround = candidate.GetComponent<Collider>();
                        if (candidate.GetComponent<MeshRenderer>() != null) islandMaterials = candidate.GetComponent<MeshRenderer>().sharedMaterials;
                        break;
                    case "Player": player = candidate.transform; break;
                }
            }
            if (leverGroup == null || plateGroup == null || collectGroup == null || connectGroup == null || raceGroup == null || ringGroup == null || player == null)
            {
                Error = "A l'escena Joc hi falta algun grup de missions (LeverQuest, PresurePlateQuest, CollectQuest, ConnectQuest, CursaQuest, CircuitAeriQuest) o el Player.";
                return;
            }

            guideNpc = leverGroup.GetComponentInChildren<MissionNPC>(true);
            plateNpc = plateGroup.GetComponentInChildren<MissionNPC>(true);
            polNpc = collectGroup.GetComponentInChildren<MissionNPC>(true);
            laiaNpc = connectGroup.GetComponentInChildren<MissionNPC>(true);
            maxNpc = raceGroup.GetComponentInChildren<MissionNPC>(true);
            brunaNpc = ringGroup.GetComponentInChildren<MissionNPC>(true);
            raceGoal = raceGroup.GetComponentInChildren<TimeTrialChallenge>(true);
            cubes.AddRange(collectGroup.GetComponentsInChildren<MissionCollectible>(true));
            rings.AddRange(ringGroup.GetComponentsInChildren<MissionCollectible>(true));

            PlatformLinkTrigger oldRescue = connectGroup.GetComponentInChildren<PlatformLinkTrigger>(true);
            RescueRoute oldRoute = connectGroup.GetComponentInChildren<RescueRoute>(true);
            trappedAnimal = oldRescue != null ? oldRescue.RescuedAnimal : oldRoute != null ? oldRoute.RescuedAnimal : connectGroup.Find("Marieta");

            if (guideNpc == null || plateNpc == null || polNpc == null || laiaNpc == null || maxNpc == null || brunaNpc == null ||
                raceGoal == null || trappedAnimal == null || cubes.Count < 4 || rings.Count < 5)
                Error = "A l'escena Joc hi falta algun NPC o objecte de les missions (els 6 NPCs, la meta de la cursa, l'animal atrapat, 4 cubs i 5 cèrcols).";
        }

        // Abans de treure l'illa vella: a quina alçada del terra és cada objecte (així es pot posar igual al terreny nou)
        public void MeasureOldHeights()
        {
            var measured = new List<Transform> { guideNpc.transform, plateNpc.transform, polNpc.transform, laiaNpc.transform, maxNpc.transform, brunaNpc.transform };
            foreach (Transform child in leverGroup) measured.Add(child);
            foreach (Transform child in plateGroup) measured.Add(child);
            foreach (Transform item in measured)
            {
                if (heightAbove.ContainsKey(item) || oldGround == null) continue;
                if (oldGround.Raycast(new Ray(new Vector3(item.position.x, oldGround.bounds.max.y + 5f, item.position.z), Vector3.down), out RaycastHit hit, oldGround.bounds.size.y + 10f)
                    && item.position.y - hit.point.y < 6f)
                    heightAbove[item] = item.position.y - hit.point.y;
            }
        }

        public void RemoveOldWorld()
        {
            foreach (GameObject candidate in scene.GetRootGameObjects())
                if (System.Array.IndexOf(OldWorld, candidate.name) >= 0) Object.DestroyImmediate(candidate);

            // Del rescat només es queden la Laia i l'animal atrapat: les illes i la zona es fan de nou
            var remove = new List<GameObject>();
            foreach (Transform child in connectGroup)
                if (child != laiaNpc.transform && child != trappedAnimal) remove.Add(child.gameObject);
            foreach (GameObject item in remove) Object.DestroyImmediate(item);

            root = new GameObject("MonIlla").transform;
            SceneManager.MoveGameObjectToScene(root.gameObject, scene);
        }

        // --- Models i materials nous (a la carpeta Assets/Mon) ---

        public void CreateAssets()
        {
            if (!AssetDatabase.IsValidFolder(AssetFolder)) AssetDatabase.CreateFolder("Assets", "Mon");

            // Els materials de les illes de Joc: la gespa (verd; la mateixa on GrassField fa créixer l'herba) i la terra de les vores (marró)
            foreach (Material material in islandMaterials)
            {
                if (material == null) continue;
                Color color = material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : material.color;
                if (color.g > color.r * 1.1f && color.g > color.b * 1.1f) { if (grassMaterial == null) grassMaterial = material; }
                else if (dirtMaterial == null) dirtMaterial = material;
            }
            GrassField grass = Object.FindAnyObjectByType<GrassField>();
            if (grass != null && grass.grassMaterials.Count > 0 && grass.grassMaterials[0] != null) grassMaterial = grass.grassMaterials[0];

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            sandMaterial = SaveMaterial("Sorra", lit, m =>
            {
                m.SetColor("_BaseColor", new Color(0.87f, 0.79f, 0.56f));
                m.SetFloat("_Smoothness", 0.1f);
            });
            if (grassMaterial == null) grassMaterial = SaveMaterial("Gespa", lit, m => m.SetColor("_BaseColor", new Color(0.36f, 0.62f, 0.25f)));
            if (dirtMaterial == null) dirtMaterial = SaveMaterial("Terra", lit, m => m.SetColor("_BaseColor", new Color(0.45f, 0.30f, 0.20f)));
            waterMaterial = SaveMaterial("Aigua", Shader.Find("TFG/Aigua"), m =>
            {
                m.SetFloat("_WaveHeight", 0.35f);
                m.SetFloat("_WaveLength", 26f);
                m.SetFloat("_Specular", 0.3f);
                m.SetFloat("_Shininess", 90f);
            });
        }

        private Material SaveMaterial(string name, Shader shader, System.Action<Material> setup)
        {
            string path = AssetFolder + "/" + name + ".mat";
            Material material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            setup(material);
            EditorUtility.SetDirty(material);
            return material;
        }

        private Mesh SaveMesh(Mesh mesh, string name)
        {
            string path = AssetFolder + "/" + name + ".asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        // --- El terreny ---

        public void CreateTerrain()
        {
            // Els llocs de les missions, abans de fer el terreny: s'hi fan clarianes planes
            spawn = IslandShape.At(-90f, 0.8f);
            guide = IslandShape.At(-90f, 0.58f);
            plateCentre = IslandShape.At(-145f, 0.42f);
            pol = IslandShape.At(172f, 0.62f);
            laia = IslandShape.At(LaiaAngle, 0.74f);
            treeSpot = IslandShape.At(70f, 0.22f);
            bruna = treeSpot + ArcDirection(-45f) * 40f;
            hillTop = IslandShape.At(-52f, 0.42f);

            IslandShape.Clearings.Clear();
            IslandShape.Hills.Clear();
            IslandShape.Hills.Add(new Vector4(hillTop.x, hillTop.z, 30f, 8f));
            Vector3 northHill = IslandShape.At(112f, 0.48f);
            IslandShape.Hills.Add(new Vector4(northHill.x, northHill.z, 22f, 7f));
            AddClearing(spawn, 10f, 3f);
            AddClearing((guide + spawn) * 0.5f + Vector3.forward * 6f, 26f, 3f);
            AddClearing(plateCentre, 36f, 3f);
            AddClearing(pol, 12f, 3f);
            AddClearing(laia, 12f, 3f);
            AddClearing(treeSpot, 22f, 3.5f);
            AddClearing(bruna, 10f, 3f);

            Mesh mesh = SaveMesh(TerrainMesh(), "Illa_Terreny");
            GameObject island = new GameObject("Illa");
            island.transform.SetParent(root, false);
            // No és «static»: si Unity l'ajuntés amb altres malles en començar el joc, GrassField no podria saber on hi ha gespa
            island.layer = LayerMask.NameToLayer("Walkable");
            island.AddComponent<MeshFilter>().sharedMesh = mesh;
            island.AddComponent<MeshRenderer>().sharedMaterials = new[] { grassMaterial, sandMaterial, dirtMaterial };
            MeshCollider collider = island.AddComponent<MeshCollider>();
            collider.sharedMesh = mesh;
            terrain = collider;
            Physics.SyncTransforms();
        }

        private static void AddClearing(Vector3 point, float radius, float height) => IslandShape.Clearings.Add(new Vector4(point.x, point.z, radius, height));

        // Una quadrícula de 4 m amb cares planes (cada triangle té els seus vèrtexs): gespa, sorra a la platja i terra als pendents
        private static Mesh TerrainMesh()
        {
            const float half = 165f, cell = 4f;
            int cells = Mathf.CeilToInt(half * 2f / cell);
            float[,] heights = new float[cells + 1, cells + 1];
            for (int i = 0; i <= cells; i++)
                for (int j = 0; j <= cells; j++)
                    heights[i, j] = IslandShape.Height(-half + i * cell, -half + j * cell);

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var groups = new[] { new List<int>(), new List<int>(), new List<int>() }; // gespa, sorra, terra

            for (int i = 0; i < cells; i++)
            {
                for (int j = 0; j < cells; j++)
                {
                    if (heights[i, j] < -2.5f && heights[i + 1, j] < -2.5f && heights[i, j + 1] < -2.5f && heights[i + 1, j + 1] < -2.5f) continue;

                    Vector3 a = Corner(i, j), b = Corner(i + 1, j), c = Corner(i, j + 1), d = Corner(i + 1, j + 1);
                    if ((i + j) % 2 == 0)
                    {
                        AddTriangle(a, c, b);
                        AddTriangle(b, c, d);
                    }
                    else
                    {
                        AddTriangle(a, c, d);
                        AddTriangle(a, d, b);
                    }
                }
            }

            Mesh mesh = new Mesh { name = "Illa_Terreny" };
            mesh.indexFormat = vertices.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.subMeshCount = 3;
            for (int g = 0; g < 3; g++) mesh.SetTriangles(groups[g], g);
            mesh.RecalculateBounds();
            return mesh;

            Vector3 Corner(int i, int j) => new Vector3(-half + i * cell, heights[i, j], -half + j * cell);

            void AddTriangle(Vector3 p0, Vector3 p1, Vector3 p2)
            {
                Vector3 normal = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                Vector3 centre = (p0 + p1 + p2) / 3f;
                float sandLine = 1.2f + 0.8f * (Mathf.PerlinNoise(centre.x / 9f + 3.3f, centre.z / 9f + 7.1f) - 0.5f);
                int group = centre.y < sandLine ? 1 : normal.y < 0.75f ? 2 : 0;
                int first = vertices.Count;
                vertices.Add(p0);
                vertices.Add(p1);
                vertices.Add(p2);
                normals.Add(normal);
                normals.Add(normal);
                normals.Add(normal);
                groups[group].Add(first);
                groups[group].Add(first + 1);
                groups[group].Add(first + 2);
            }
        }

        // L'alçada del terreny en un punt (el terreny ja té col·lisionador)
        private float GroundY(Vector3 point)
        {
            return terrain.Raycast(new Ray(new Vector3(point.x, 300f, point.z), Vector3.down), out RaycastHit hit, 600f) ? hit.point.y : IslandShape.Height(point.x, point.z);
        }

        private Vector3 OnGround(Vector3 point, float above = 0f) => new Vector3(point.x, GroundY(point) + above, point.z);

        // --- El mar ---

        public void CreateSea()
        {
            // Quadrícula de 5 m amb els vèrtexs una mica desplaçats a l'atzar: així les cares no fan un dibuix repetit
            const float size = 1300f, cell = 5f, jitter = 1.6f;
            int cells = Mathf.RoundToInt(size / cell);
            var vertices = new Vector3[(cells + 1) * (cells + 1)];
            var normals = new Vector3[vertices.Length];
            System.Random seaRandom = new System.Random(Seed + 7);
            for (int i = 0; i <= cells; i++)
            {
                for (int j = 0; j <= cells; j++)
                {
                    bool border = i == 0 || j == 0 || i == cells || j == cells;
                    float dx = border ? 0f : ((float)seaRandom.NextDouble() * 2f - 1f) * jitter;
                    float dz = border ? 0f : ((float)seaRandom.NextDouble() * 2f - 1f) * jitter;
                    vertices[i * (cells + 1) + j] = new Vector3(-size / 2f + i * cell + dx, 0f, -size / 2f + j * cell + dz);
                    normals[i * (cells + 1) + j] = Vector3.up;
                }
            }
            var triangles = new int[cells * cells * 6];
            int t = 0;
            for (int i = 0; i < cells; i++)
            {
                for (int j = 0; j < cells; j++)
                {
                    int a = i * (cells + 1) + j, b = (i + 1) * (cells + 1) + j, c = a + 1, d = b + 1;
                    triangles[t++] = a; triangles[t++] = c; triangles[t++] = b;
                    triangles[t++] = b; triangles[t++] = c; triangles[t++] = d;
                }
            }
            Mesh mesh = new Mesh { name = "Mar", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.triangles = triangles;
            mesh.bounds = new Bounds(Vector3.zero, new Vector3(size, 4f, size));
            SaveMesh(mesh, "Mar");

            GameObject sea = new GameObject("Mar");
            sea.transform.SetParent(root, false);
            sea.layer = LayerMask.NameToLayer("Water");
            sea.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = sea.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = waterMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // L'aigua de veritat: un volum just per sota de les ones; qui hi cau torna a terra
            GameObject water = new GameObject("Aigua");
            water.transform.SetParent(root, false);
            water.layer = LayerMask.NameToLayer("Water");
            BoxCollider box = water.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = new Vector3(0f, -3.6f, 0f);
            box.size = new Vector3(size, 6f, size);
            water.AddComponent<WaterVolume>();
        }

        // --- Els arbres ---

        public void CreateTrees()
        {
            GameObject treeA = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Assets/Tree.fbx");
            GameObject treeB = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Assets/Tree2.fbx");

            // L'arbre gran del mig: la cursa és fins a dalt de tot
            worldTree = PlaceTree(treeB, treeSpot, WorldTreeScale, 20f, "Arbre gran");

            // El bosc dels cèrcols: arbres alts en arc al voltant de l'arbre gran, prou a prop per balancejar-se d'un a l'altre.
            // Si un lloc no va bé (una missió, la costa, el turó), es busca a prop
            for (int i = 0; i < ForestAngles.Length; i++)
            {
                if (!FindArcSpot(ForestAngles[i], out Vector3 spot)) continue;
                forest.Add(PlaceTree(i % 2 == 0 ? treeA : treeB, spot, 9.5f + (i % 3) * 0.75f, 35f + i * 47f, "Arbre del bosc " + (i + 1)));
            }

            // Arbres per tota l'illa, repartits a uns TreeSpacing metres entre ells: sempre n'hi ha algun a l'abast per
            // balancejar-se o per lligar-hi un pont. Els llocs es proven en un ordre a l'atzar (sempre el mateix)
            var candidates = new List<Vector3>();
            for (float x = -104f; x <= 104f; x += 8f)
                for (float z = -104f; z <= 104f; z += 8f)
                    candidates.Add(new Vector3(x + Jitter(3f), 0f, z + Jitter(3f)));
            for (int i = candidates.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
            }
            int added = 0;
            foreach (Vector3 spot in candidates)
            {
                if (added >= ExtraTrees) break;
                if (!GoodTreeSpot(spot, TreeSpacing)) continue;
                added++;
                PlaceTree(added % 2 == 0 ? treeB : treeA, spot, 8f + (float)random.NextDouble() * 3f, (float)random.NextDouble() * 360f, "Arbre " + added);
            }
            TreeCount = trees.Count;
        }

        private float Jitter(float amount) => ((float)random.NextDouble() * 2f - 1f) * amount;

        // Un arbre no va a la platja, ni a sobre d'una missió, ni al turó del cub, ni al camí de l'animal rescatat fins a la Laia,
        // ni massa a prop d'un altre arbre
        private bool GoodTreeSpot(Vector3 spot, float spacing)
        {
            Vector3 shore = IslandShape.At(LaiaAngle, 1f);
            return IslandShape.Coast(spot.x, spot.z) <= 0.86f && !NearClearing(spot, 0f) &&
                   Vector3.Distance(Flat(spot), Flat(hillTop)) > 24f && DistanceToSegment(Flat(spot), Flat(laia), Flat(shore)) > 14f &&
                   !TooCloseToTree(spot, spacing);
        }

        private static float DistanceToSegment(Vector3 point, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / Mathf.Max(ab.sqrMagnitude, 0.0001f));
            return Vector3.Distance(point, a + ab * t);
        }

        // Un lloc per a un arbre del bosc: a l'angle i la distància triats de l'arbre gran o, si no hi va bé, una mica més enllà
        private bool FindArcSpot(float angle, out Vector3 spot)
        {
            foreach (float extra in new[] { 0f, -8f, 8f })
            {
                foreach (float turn in new[] { 0f, -10f, 10f, -20f, 20f })
                {
                    spot = treeSpot + ArcDirection(angle + turn) * (ForestRadius + extra);
                    if (GoodTreeSpot(spot, 30f)) return true;
                }
            }
            spot = Vector3.zero;
            return false;
        }

        private bool TooCloseToTree(Vector3 point, float distance)
        {
            foreach (GameObject tree in trees)
            {
                float limit = tree == worldTree ? distance + 8f : distance;
                if (Vector3.Distance(Flat(point), Flat(tree.transform.position)) < limit) return true;
            }
            return false;
        }

        private bool NearClearing(Vector3 point, float margin)
        {
            foreach (Vector4 clearing in IslandShape.Clearings)
                if (Vector2.Distance(new Vector2(point.x, point.z), new Vector2(clearing.x, clearing.y)) < clearing.z + margin) return true;
            return false;
        }

        // Un arbre del model, escalat (k vegades la mida del model), amb la vora del tronc clavada a terra. Tot és de la capa Climbing:
        // es pot escalar i s'hi pot enganxar el fil
        private GameObject PlaceTree(GameObject model, Vector3 spot, float scale, float yaw, string name)
        {
            GameObject tree = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            tree.name = name;
            tree.transform.SetParent(root, true);
            tree.transform.localScale = model.transform.localScale * scale;
            tree.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * model.transform.rotation;
            tree.transform.position = OnGround(spot);
            tree.transform.position += Vector3.up * TreeRooter.GroundOffset(tree.transform, terrain);
            SetLayer(tree, LayerMask.NameToLayer("Climbing"));
            tree.isStatic = true;
            trees.Add(tree);
            Physics.SyncTransforms();
            return tree;
        }

        // Les copes de l'arbre (els icosàedres), de la més baixa a la més alta
        private static List<Collider> Canopies(GameObject tree)
        {
            var canopies = new List<Collider>();
            foreach (Collider collider in tree.GetComponentsInChildren<Collider>())
                if (collider.gameObject != tree) canopies.Add(collider);
            canopies.Sort((a, b) => a.bounds.max.y.CompareTo(b.bounds.max.y));
            return canopies;
        }

        // Dalt de tot d'un col·lisionador, sobre el seu centre
        private static Vector3 TopOf(Collider collider)
        {
            Vector3 centre = collider.bounds.center;
            return collider.Raycast(new Ray(new Vector3(centre.x, collider.bounds.max.y + 5f, centre.z), Vector3.down), out RaycastHit hit, collider.bounds.size.y + 10f)
                ? hit.point : new Vector3(centre.x, collider.bounds.max.y, centre.z);
        }

        // --- Les roques de la costa i la roca enmig del mar ---

        public void CreateRocks()
        {
            GameObject[] models =
            {
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Assets/Roca_1.fbx"),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Assets/Roca_2.fbx"),
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Assets/Roca_3.fbx"),
            };

            // Roques a la vora de l'aigua, mig enfonsades (no davant de la platja de l'inici ni a la ruta del rescat)
            for (int i = 0; i < 18; i++)
            {
                float angle = -180f + i * 20f + (float)random.NextDouble() * 10f;
                if (Mathf.Abs(Mathf.DeltaAngle(angle, -90f)) < 16f || Mathf.Abs(Mathf.DeltaAngle(angle, LaiaAngle)) < 14f || Mathf.Abs(Mathf.DeltaAngle(angle, 38f)) < 8f) continue;
                Vector3 spot = IslandShape.At(angle, 1.0f + (float)random.NextDouble() * 0.06f);
                GameObject rock = PlaceRock(models[i % 3], spot, 9f + (float)random.NextDouble() * 9f, "Roca de la costa " + (i + 1));
                rock.transform.position += Vector3.down * 1.2f;
            }

            // Una roca alta dins del mar, al nord-est: a dalt hi ha un cub daurat (cal fer-hi un pont)
            Vector3 stack = IslandShape.At(38f, 1.0f) + IslandShape.Direction(38f) * 21f;
            GameObject seaStack = PlaceRock(models[0], stack, 26f, "Roca del mar");
            Collider stackCollider = seaStack.GetComponentInChildren<Collider>();
            float top = stackCollider.bounds.max.y;
            seaStack.transform.position += Vector3.up * (11f - top);
            seaStack.layer = LayerMask.NameToLayer("Climbing");
            SetLayer(seaStack, LayerMask.NameToLayer("Climbing"));
            Physics.SyncTransforms();
            seaStackTop = new GameObject("Dalt de la roca del mar").transform;
            seaStackTop.SetParent(root, false);
            seaStackTop.position = TopOf(stackCollider);
        }

        private GameObject PlaceRock(GameObject model, Vector3 spot, float scale, string name)
        {
            GameObject rock = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            rock.name = name;
            rock.transform.SetParent(root, true);
            rock.transform.localScale = model.transform.localScale * scale;
            rock.transform.rotation = Quaternion.Euler((float)random.NextDouble() * 20f - 10f, (float)random.NextDouble() * 360f, (float)random.NextDouble() * 20f - 10f) * model.transform.rotation;
            rock.transform.position = OnGround(spot);
            SetLayer(rock, LayerMask.NameToLayer("Walkable"));
            rock.isStatic = true;
            Physics.SyncTransforms();
            return rock;
        }

        // --- Les missions ---

        public void PlaceQuests()
        {
            // L'Àvia Marieta (la guia) i la palanca, a prop d'on comença l'aranya: tot el grup es mou junt
            MoveGroup(leverGroup, guideNpc.transform.position, guide);
            // La placa de pressió, al sud-oest: el centre del grup, al centre de la clariana
            MoveGroup(plateGroup, Centroid(plateGroup), plateCentre);

            // En Pol i els cubs: un a terra darrere d'una roca, un a dalt del turó, un a la roca del mar i un a dalt d'un arbre del bosc
            PlaceNpc(polNpc, pol);
            Vector3 behindRock = IslandShape.At(166f, 0.86f);
            PlaceRock(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Assets/Roca_1.fbx"), behindRock + IslandShape.Direction(166f) * -2f, 10f, "Roca del cub");
            cubes[0].transform.position = OnGround(behindRock + IslandShape.Direction(166f) * 5f, 1.2f);
            cubes[1].transform.position = OnGround(hillTop, 1.4f);
            cubes[2].transform.position = seaStackTop.position + Vector3.up * 1.4f;
            cubes[3].transform.position = TopOf(Canopies(forest[Mathf.Min(2, forest.Count - 1)])[0]) + Vector3.up * 1.4f;

            // En Max, al peu de l'arbre gran, i la meta de la cursa a dalt de tot
            Vector3 trunk = Flat(worldTree.transform.position);
            PlaceNpc(maxNpc, trunk + (Flat(spawn) - trunk).normalized * 16f);
            raceGoal.transform.position = TopOf(Canopies(worldTree)[^1]) + Vector3.up * 1.5f;

            // La Bruna, a l'entrada del bosc; els cèrcols, entre parelles d'arbres del bosc (les més properes primer),
            // a mitja alçada i lluny de les branques
            PlaceNpc(brunaNpc, bruna);
            List<(GameObject, GameObject)> pairs = RingPairs();
            for (int i = 0; i < rings.Count && i < pairs.Count; i++)
            {
                (GameObject a, GameObject b) = pairs[i];
                Vector3 from = Flat(a.transform.position), to = Flat(b.transform.position);
                Transform ring = rings[i].transform;
                ring.position = RingSpot((from + to) * 0.5f, to - from, Mathf.Min(Canopies(a)[0].bounds.min.y, Canopies(b)[0].bounds.min.y));
                FaceRing(ring, to - from);
            }
            // La Laia i el rescat: tres illetes dins del mar, que cal unir amb ponts fins a la platja
            PlaceNpc(laiaNpc, laia);
            CreateRescueRoute();

            // L'aranya comença a la platja del sud, mirant cap a la guia
            Vector3 start = OnGround(spawn, 1f);
            player.SetPositionAndRotation(start, Quaternion.LookRotation(Flat(guide - spawn)));
            Camera camera = Camera.main != null ? Camera.main : Object.FindAnyObjectByType<Camera>();
            if (camera != null)
            {
                camera.transform.position = start - Flat(guide - spawn).normalized * 8f + Vector3.up * 4f;
                camera.transform.LookAt(start);
                camera.farClipPlane = Mathf.Max(camera.farClipPlane, 1200f);
            }
        }

        private static Vector3 Centroid(Transform group)
        {
            Vector3 sum = Vector3.zero;
            foreach (Transform child in group) sum += child.position;
            return group.childCount > 0 ? sum / group.childCount : group.position;
        }

        // Mou tot un grup (l'NPC i els seus objectes) perquè «anchor» quedi a «target», i posa cada objecte a la mateixa alçada del terra que tenia
        private void MoveGroup(Transform group, Vector3 anchor, Vector3 target)
        {
            Vector3 shift = Flat(target - anchor);
            var children = new List<Transform>();
            foreach (Transform child in group) children.Add(child);
            foreach (Transform child in children)
            {
                Vector3 point = child.position + shift;
                float above = heightAbove.TryGetValue(child, out float measured) ? measured : 1f;
                child.position = OnGround(point, above);
            }
        }

        private void PlaceNpc(MissionNPC npc, Vector3 point)
        {
            float above = heightAbove.TryGetValue(npc.transform, out float measured) ? measured : 0.9f;
            npc.transform.position = OnGround(point, above);
            Vector3 look = Flat(spawn - point);
            if (look.sqrMagnitude > 0.01f) npc.transform.rotation = Quaternion.LookRotation(look);
        }

        // Parelles d'arbres per als cèrcols: els del bosc seguits (en l'ordre de l'arc) i, si en falten, cada arbre del bosc
        // amb l'arbre més proper que no sigui l'arbre gran. Primer les parelles més properes
        private List<(GameObject, GameObject)> RingPairs()
        {
            var pairs = new List<(GameObject, GameObject)>();
            for (int i = 0; i + 1 < forest.Count; i++) pairs.Add((forest[i], forest[i + 1]));
            if (pairs.Count < rings.Count)
            {
                foreach (GameObject tree in forest)
                {
                    GameObject nearest = null;
                    foreach (GameObject other in trees)
                    {
                        if (other == tree || other == worldTree || forest.Contains(other)) continue;
                        if (nearest == null || Distance(tree, other) < Distance(tree, nearest)) nearest = other;
                    }
                    if (nearest != null) pairs.Add((tree, nearest));
                }
            }
            pairs.Sort((p, q) => Distance(p.Item1, p.Item2).CompareTo(Distance(q.Item1, q.Item2)));
            return pairs;
        }

        private static float Distance(GameObject a, GameObject b) => Vector3.Distance(Flat(a.transform.position), Flat(b.transform.position));

        // On va un cèrcol: entre dos arbres, una mica per sota de les copes; si toca alguna branca, es busca un lloc a prop més net
        private Vector3 RingSpot(Vector3 middle, Vector3 along, float canopyBottom)
        {
            int solid = LayerMask.GetMask("Walkable", "Climbing");
            Vector3 side = Vector3.Cross(Vector3.up, Flat(along).normalized);
            float ground = GroundY(middle);
            float best = Mathf.Max(ground + 12f, canopyBottom - 3f);
            foreach (float lateral in new[] { 0f, 4f, -4f, 8f, -8f })
            {
                for (float height = best; height >= ground + 10f; height -= 2f)
                {
                    Vector3 spot = middle + side * lateral;
                    spot.y = height;
                    if (Physics.OverlapSphere(spot, 4f, solid, QueryTriggerInteraction.Ignore).Length == 0) return spot;
                }
            }
            middle.y = best;
            return middle;
        }

        // El cèrcol es gira perquè s'hi passi en la direcció del camí (el model té el forat cap a Z)
        private static void FaceRing(Transform ring, Vector3 direction)
        {
            Quaternion baseRotation = ring.rotation;
            Bounds local = ring.GetComponent<MeshFilter>() != null ? ring.GetComponent<MeshFilter>().sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one);
            Vector3 thinLocal = local.size.x < local.size.y && local.size.x < local.size.z ? Vector3.right : local.size.y < local.size.z ? Vector3.up : Vector3.forward;
            Vector3 thinWorld = baseRotation * thinLocal;
            ring.rotation = Quaternion.FromToRotation(thinWorld, Flat(direction).normalized) * baseRotation;
        }

        private void CreateRescueRoute()
        {
            Vector3 away = IslandShape.Direction(LaiaAngle);
            Vector3 side = Vector3.Cross(Vector3.up, away).normalized;
            float coast = IslandShape.CoastRadius(LaiaAngle * Mathf.Deg2Rad);
            GameObject islandModel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Assets/Island.fbx");

            // De l'animal cap a la platja: l'illeta de l'animal, dues illetes pel mig i el terreny
            // Illetes baixes: la part de dalt a uns 3 m sobre el mar i la roca de sota dins l'aigua
            Collider trapped = PlaceIslet(islandModel, away * (coast + 46f) + side * 3f, 3.2f, 14f, 30f, "Illeta de l'animal");
            Collider first = PlaceIslet(islandModel, away * (coast + 28f) - side * 5f, 2.8f, 11f, 140f, "Illeta 1");
            Collider second = PlaceIslet(islandModel, away * (coast + 12f) + side * 4f, 2.4f, 11f, 250f, "Illeta 2");
            var platforms = new List<Collider> { trapped, first, second, terrain };

            Vector3 animalSpot = TopOf(trapped);
            trappedAnimal.position = animalSpot + Vector3.up * 0.3f;
            trappedAnimal.rotation = Quaternion.LookRotation(-away);

            GameObject routeObject = new GameObject("RutaRescat");
            routeObject.transform.SetParent(connectGroup, false);
            routeObject.transform.position = animalSpot;

            var tops = new List<Vector3> { animalSpot, TopOf(first), TopOf(second), OnGround(laia) };
            Vector3 landEdge = Shore(OnGround(laia), tops[2]);
            var gaps = new Transform[platforms.Count - 1];
            for (int i = 0; i < gaps.Length; i++)
            {
                Vector3 a = RescueRouteBuilder.EdgeToward(platforms[i], tops[i], tops[i + 1]);
                Vector3 b = platforms[i + 1] == terrain ? landEdge : RescueRouteBuilder.EdgeToward(platforms[i + 1], tops[i + 1], tops[i]);
                gaps[i] = RescueRouteBuilder.NewPoint("Buit " + (i + 1), routeObject.transform, (a + b) * 0.5f + Vector3.up);
            }
            Transform safePoint = RescueRouteBuilder.NewPoint("Lloc segur", routeObject.transform, OnGround(laia + Flat(landEdge - laia).normalized * 2.5f));

            RescueRoute route = routeObject.AddComponent<RescueRoute>();
            RescueRouteBuilder.SetupRoute(route, laiaNpc.missionToGive != null ? laiaNpc.missionToGive.missionID : "conectar_plataformas", platforms, gaps, trappedAnimal, safePoint);
            RescueRouteBuilder.CreateShortBridgeZone(connectGroup, landEdge, RescueRouteBuilder.EdgeToward(trapped, animalSpot, landEdge), away);
            RescueRouteBuilder.ApplyRouteTexts(laiaNpc);
        }

        // L'últim punt de terra seca anant de «from» cap a «toward» (el terreny continua una mica sota l'aigua)
        private Vector3 Shore(Vector3 from, Vector3 toward)
        {
            Vector3 direction = Flat(toward - from).normalized;
            Vector3 last = from;
            for (float d = 0f; d < 120f; d += 0.25f)
            {
                Vector3 point = OnGround(from + direction * d);
                if (point.y < 0.5f) break;
                last = point;
            }
            return last;
        }

        // Una illeta: el model de l'illa, petit, amb la part de dalt a «topHeight». La resta queda sota l'aigua, com una roca
        private Collider PlaceIslet(GameObject model, Vector3 spot, float topHeight, float width, float yaw, string name)
        {
            GameObject islet = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            islet.name = name;
            islet.transform.SetParent(connectGroup, true);
            islet.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * model.transform.rotation;
            islet.transform.localScale = model.transform.localScale;
            islet.transform.position = spot;
            Physics.SyncTransforms();
            Collider collider = islet.GetComponent<Collider>();
            islet.transform.localScale = model.transform.localScale * (width / Mathf.Max(collider.bounds.size.x, collider.bounds.size.z));
            Physics.SyncTransforms();
            islet.transform.position -= Flat(collider.bounds.center - spot);
            Physics.SyncTransforms();
            islet.transform.position += Vector3.up * (topHeight - TopOf(collider).y);
            Physics.SyncTransforms();

            SetLayer(islet, LayerMask.NameToLayer("Climbing"));
            return collider;
        }

        // --- Els últims retocs ---

        public void Finish()
        {
            // Amb el mar, l'horitzó es veu més lluny: la boira comença i acaba més enllà
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 110f;
            RenderSettings.fogEndDistance = 600f;

            // L'herba creix a la gespa del terreny nou (es torna a fer cada vegada que es carrega l'escena)
            GrassField grass = Object.FindAnyObjectByType<GrassField>();
            if (grass != null) grass.Generate();
        }

        private static void SetLayer(GameObject target, int layer)
        {
            foreach (Transform part in target.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = layer;
        }

        private static Vector3 Flat(Vector3 vector)
        {
            vector.y = 0f;
            return vector;
        }
    }
}
