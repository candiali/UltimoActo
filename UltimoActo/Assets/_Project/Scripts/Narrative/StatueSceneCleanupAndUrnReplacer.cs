using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UltimoActo.Interaction;

namespace UltimoActo.Narrative
{
    /// <summary>
    /// Garantiza en tiempo de ejecución que no quede ninguna estatua de bailarina
    /// ni modelos rotos/rosas en la escena, reemplazándolos por urnas neoclásicas
    /// y una fuente clásica escalonada en el patio.
    /// </summary>
    public static class StatueSceneCleanupAndUrnReplacer
    {
        private static readonly HashSet<string> StatueRootNames = new HashSet<string>
        {
            "PLACEHOLDER_Statue_Bella_Fountain",
            "PLACEHOLDER_Statue_Rota_Fountain",
            "StatueDebris_Ruins_Fountain",
            "Courtyard_BallerinaStatue_1929",
            "Courtyard_BallerinaStatue_Ruins",
            "FountainStatue_WarmRimLight_1929",
            "FountainStatue_MoonRimLight_Ruins",
            "CourtyardFountain_WaterJets_PS_1929",
            "Fountain_WaterSpray_1929",
            "Silueta_Alumna_Tras_Biombo"
        };

        private static readonly HashSet<string> StatuePartNames = new HashSet<string>
        {
            "Statue_Torso",
            "Statue_Head",
            "Statue_Tutu",
            "Statue_Arm_L",
            "Statue_Arm_R",
            "Supporting_Leg",
            "Arabesque_Leg",
            "Tutu_Skirt",
            "Torso",
            "Head",
            "Crown"
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void OnAfterSceneLoad()
        {
            CleanupAndReplaceAllStatues(isEditor: false);
        }

        public static int CleanupAndReplaceAllStatues(bool isEditor)
        {
            int removedCount = 0;
            Transform[] allTransforms = Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            Material fallbackMarbleMat = null;
            Material fallbackGoldMat = null;
            Material fallbackWaterMat = null;
            Material fallbackMossMat = null;

            foreach (Transform t in allTransforms)
            {
                if (t == null) continue;
                Renderer r = t.GetComponent<Renderer>();
                if (r != null && r.sharedMaterial != null)
                {
                    string mn = r.sharedMaterial.name;
                    if (fallbackMarbleMat == null && (mn.Contains("BoiserieCream") || mn.Contains("StatueStone") || mn.Contains("WarmGreyStone")))
                        fallbackMarbleMat = r.sharedMaterial;
                    if (fallbackGoldMat == null && (mn.Contains("AntiqueGold") || mn.Contains("Gold")))
                        fallbackGoldMat = r.sharedMaterial;
                    if (fallbackWaterMat == null && mn.Contains("CrystalWater"))
                        fallbackWaterMat = r.sharedMaterial;
                    if (fallbackMossMat == null && (mn.Contains("Moss") || mn.Contains("WallCrackedRuins")))
                        fallbackMossMat = r.sharedMaterial;
                }
            }

            List<GameObject> toDestroy = new List<GameObject>();
            List<Transform> pedestalsToDecorate = new List<Transform>();
            Transform decor1929 = null;
            Transform decorRuins = null;

            foreach (Transform t in allTransforms)
            {
                if (t == null) continue;
                string n = t.name;

                if (n == "Decor_1929" && t.parent != null && t.parent.name.StartsWith("2_"))
                    decor1929 = t;
                else if (n == "Decor_Ruins" && t.parent != null && t.parent.name.StartsWith("2_"))
                    decorRuins = t;

                if (StatueRootNames.Contains(n))
                {
                    toDestroy.Add(t.gameObject);
                    continue;
                }

                if (StatuePartNames.Contains(n) && IsUnderStatueParent(t))
                {
                    toDestroy.Add(t.gameObject);
                    continue;
                }

                // Cualquier malla que use materiales antiguos Mat_Statue_* (o shader faltante/rosa)
                Renderer rend = t.GetComponent<Renderer>();
                if (rend != null && rend.sharedMaterial != null)
                {
                    string matName = rend.sharedMaterial.name;
                    if (matName.StartsWith("Mat_Statue_") ||
                        (rend.sharedMaterial.shader != null && rend.sharedMaterial.shader.name == "Hidden/InternalErrorShader"))
                    {
                        if (!n.Contains("Pedestal") && !n.Contains("Plataforma") && !n.Contains("Placa"))
                        {
                            toDestroy.Add(t.gameObject);
                            continue;
                        }
                    }
                }

                if ((n.StartsWith("Estatua_Bailarina_") || n == "Mesh_Estatua_NO" || n == "Mesh_Estatua_SO" || n == "Mesh_Estatua_Elena_Vesper")
                    && t.Find("Urna_Cuerpo") == null)
                {
                    pedestalsToDecorate.Add(t);
                }
            }

            foreach (GameObject go in toDestroy)
            {
                if (go == null) continue;
                if (isEditor) Object.DestroyImmediate(go);
                else Object.Destroy(go);
                removedCount++;
            }

            // Reemplazar cada pedestal vacío por una urna neoclásica ornamental
            foreach (Transform ped in pedestalsToDecorate)
            {
                if (ped == null) continue;
                if (ped.Find("Base_Pedestal") == null && ped.Find("Cornisa_Pedestal") == null) continue;
                if (ped.Find("Urna_Cuerpo") != null) continue;

                Material urnMat = fallbackMarbleMat;
                Transform cornice = ped.Find("Cornisa_Pedestal");
                if (cornice != null && cornice.GetComponent<Renderer>() != null)
                    urnMat = cornice.GetComponent<Renderer>().sharedMaterial;

                BuildUrnOnPedestal(ped, urnMat, fallbackGoldMat ?? urnMat);
            }

            // Reemplazar la fuente del patio con la taza escalonada neoclásica
            Vector3 fPos = new Vector3(0f, 0f, -15.5f);
            if (decor1929 != null && decor1929.Find("Courtyard_FountainCenterpiece_1929") == null)
            {
                BuildFountainCenterpiece(decor1929, "Courtyard_FountainCenterpiece_1929", fPos + new Vector3(0f, 2.0f, 0f),
                    fallbackMarbleMat, fallbackGoldMat ?? fallbackMarbleMat, fallbackWaterMat, ruined: false, decor1929.gameObject.layer);
            }
            if (decorRuins != null && decorRuins.Find("Courtyard_FountainCenterpiece_Ruins") == null)
            {
                BuildFountainCenterpiece(decorRuins, "Courtyard_FountainCenterpiece_Ruins", fPos + new Vector3(0f, 1.98f, 0f),
                    fallbackMossMat ?? fallbackMarbleMat, fallbackMossMat ?? fallbackMarbleMat, null, ruined: true, decorRuins.gameObject.layer);
            }

            // Pulido adicional de escena: despejar barras que bloquean puertas y apoyar documentos flotantes
            removedCount += FixMisplacedSceneProps(allTransforms, fallbackMarbleMat);

            return removedCount;
        }

        private static int FixMisplacedSceneProps(Transform[] allTransforms, Material fallbackMat)
        {
            int fixedCount = 0;

            Material darkWoodMat = null;
            foreach (Transform t in allTransforms)
            {
                if (t == null) continue;
                Renderer r = t.GetComponent<Renderer>();
                if (r != null && r.sharedMaterial != null && (r.sharedMaterial.name.Contains("Mahogany") || r.sharedMaterial.name.Contains("Wood")))
                {
                    darkWoodMat = r.sharedMaterial;
                    break;
                }
            }
            if (darkWoodMat == null) darkWoodMat = fallbackMat;

            // 1. Acortar/reubicar WindowWall_BalletBarre para que no cruce la puerta en X = -19
            foreach (Transform t in allTransforms)
            {
                if (t == null) continue;
                if (t.name == "WindowWall_BalletBarre" && t.position.x < -15.0f)
                {
                    Vector3 p = t.position;
                    t.position = new Vector3(-13.5f, p.y, p.z);
                    t.localScale = new Vector3(0.45f, 1f, 1f);
                    fixedCount++;
                }
            }

            // 2. Detectar documentos/libros flotando en el aire y añadirles un pedestal de madera debajo
            WorldDocument[] docs = Object.FindObjectsByType<WorldDocument>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (WorldDocument doc in docs)
            {
                if (doc == null) continue;
                Transform dt = doc.transform;
                // Solo documentos horizontales (libros/carpetas sobre mesa, no carteles verticales de pared)
                if (dt.lossyScale.y > 0.25f) continue;
                if (dt.parent != null && dt.parent.Find($"AutoPedestal_{dt.name}") != null) continue;

                Vector3 origin = dt.position - Vector3.up * (dt.lossyScale.y * 0.5f + 0.02f);
                if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 2.2f))
                {
                    if (hit.distance > 0.14f && hit.distance < 1.65f)
                    {
                        float pedH = hit.distance;
                        float pedW = Mathf.Max(0.48f, dt.lossyScale.x + 0.14f);
                        float pedD = Mathf.Max(0.42f, dt.lossyScale.z + 0.14f);
                        GameObject ped = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        ped.name = $"AutoPedestal_{dt.name}";
                        ped.transform.SetParent(dt.parent, true);
                        ped.transform.position = new Vector3(dt.position.x, hit.point.y + pedH * 0.5f, dt.position.z);
                        ped.transform.localScale = new Vector3(pedW, pedH, pedD);
                        ped.layer = dt.gameObject.layer;
                        if (darkWoodMat != null)
                        {
                            Renderer pr = ped.GetComponent<Renderer>();
                            if (pr != null) pr.sharedMaterial = darkWoodMat;
                        }
                        fixedCount++;
                    }
                }
            }

            return fixedCount;
        }

        private static bool IsUnderStatueParent(Transform t)
        {
            Transform p = t.parent;
            while (p != null)
            {
                string pn = p.name;
                if (pn.StartsWith("Estatua_") || pn.StartsWith("Mesh_Estatua_") ||
                    pn.StartsWith("Courtyard_BallerinaStatue_") || pn.StartsWith("PLACEHOLDER_Statue_"))
                {
                    return true;
                }
                p = p.parent;
            }
            return false;
        }

        private static GameObject CreatePart(string name, PrimitiveType type, Transform parent, Vector3 localPos, Vector3 localScale, Material mat, int layer)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            go.layer = layer;
            Collider col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Object.Destroy(col);
                else Object.DestroyImmediate(col);
            }
            if (mat != null)
            {
                Renderer r = go.GetComponent<Renderer>();
                if (r != null) r.sharedMaterial = mat;
            }
            return go;
        }

        private static void BuildUrnOnPedestal(Transform parent, Material stoneMat, Material accentMat)
        {
            int layer = parent.gameObject.layer;
            CreatePart("Urna_Pie", PrimitiveType.Cylinder, parent, new Vector3(0f, 2.20f, 0f), new Vector3(0.56f, 0.14f, 0.56f), stoneMat, layer);
            CreatePart("Urna_Cuerpo", PrimitiveType.Sphere, parent, new Vector3(0f, 2.58f, 0f), new Vector3(0.88f, 0.62f, 0.88f), stoneMat, layer);
            CreatePart("Urna_Cuello", PrimitiveType.Cylinder, parent, new Vector3(0f, 2.94f, 0f), new Vector3(0.48f, 0.14f, 0.48f), stoneMat, layer);
            CreatePart("Urna_Borde", PrimitiveType.Cylinder, parent, new Vector3(0f, 3.08f, 0f), new Vector3(0.96f, 0.06f, 0.96f), accentMat ?? stoneMat, layer);
            CreatePart("Urna_Remate", PrimitiveType.Sphere, parent, new Vector3(0f, 3.32f, 0f), new Vector3(0.42f, 0.44f, 0.42f), accentMat ?? stoneMat, layer);
        }

        private static void BuildFountainCenterpiece(Transform parent, string name, Vector3 worldPos, Material bodyMat, Material accentMat, Material waterMat, bool ruined, int layer)
        {
            GameObject s = new GameObject(name);
            s.transform.SetParent(parent, false);
            s.transform.position = worldPos;
            s.layer = layer;
            if (ruined) s.transform.localRotation = Quaternion.Euler(4f, 15f, -5f);

            CreatePart("Fountain_LowerColumn", PrimitiveType.Cylinder, s.transform, new Vector3(0f, 0.35f, 0f), new Vector3(0.68f, 0.35f, 0.68f), bodyMat, layer);
            CreatePart("Fountain_UpperBasin", PrimitiveType.Cylinder, s.transform, new Vector3(0f, 0.72f, 0f), new Vector3(2.15f, 0.14f, 2.15f), bodyMat, layer);
            CreatePart("Fountain_UpperRim", PrimitiveType.Cylinder, s.transform, new Vector3(0f, 0.84f, 0f), new Vector3(2.28f, 0.06f, 2.28f), accentMat, layer);

            if (!ruined)
            {
                if (waterMat != null)
                    CreatePart("Fountain_UpperWater", PrimitiveType.Cylinder, s.transform, new Vector3(0f, 0.82f, 0f), new Vector3(1.96f, 0.03f, 1.96f), waterMat, layer);
                CreatePart("Fountain_TopSpire", PrimitiveType.Cylinder, s.transform, new Vector3(0f, 1.15f, 0f), new Vector3(0.38f, 0.36f, 0.38f), bodyMat, layer);
                CreatePart("Fountain_GoldFinial", PrimitiveType.Sphere, s.transform, new Vector3(0f, 1.62f, 0f), new Vector3(0.42f, 0.42f, 0.42f), accentMat, layer);
            }
            else
            {
                CreatePart("Fountain_BrokenSpire", PrimitiveType.Cylinder, s.transform, new Vector3(0.06f, 1.02f, -0.04f), new Vector3(0.36f, 0.24f, 0.36f), bodyMat, layer);
                CreatePart("Fountain_MossCap", PrimitiveType.Sphere, s.transform, new Vector3(0.05f, 1.24f, -0.04f), new Vector3(0.44f, 0.22f, 0.44f), accentMat, layer);
            }
        }
    }
}
