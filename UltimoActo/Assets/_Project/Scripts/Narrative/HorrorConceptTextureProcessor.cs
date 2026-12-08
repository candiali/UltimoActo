using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace UltimoActo.Narrative
{
    /// <summary>
    /// PASO A — Procesador y generador de texturas con relieve volumétrico 3D para las imágenes de terror:
    /// - Imagen X (Concept_Terror_Espectro_Velo): recorte + máscara alpha con velo translúcido, mapa de profundidad/altura 3D,
    ///   mapa de normales tangenciales (Scharr 3x3) y máscara de Oclusión Ambiental (AO) + Rim/Fresnel.
    /// - Imagen Y (Concept_Terror_Marioneta_Rota): eliminación de fondo de estudio gris, cuadrícula y textos de referencia,
    ///   conservación del cuerpo completo articulado, mapa de profundidad/altura 3D, mapa de normales y máscara AO/Rim.
    /// Además construye una malla subdividida con desplazamiento real en Z (Vertex Displacement + curvatura de relieve)
    /// para que las apariciones tengan volumen físico dentro de los espejos y en la periferia de los pasillos.
    /// </summary>
    public class HorrorConceptTextureProcessor : MonoBehaviour
    {
        public enum HorrorFigurePose
        {
            SpectreX_Frontal = 0,
            SpectreX_Profile34 = 1,
            MarionetteY_Frontal = 2,
            MarionetteY_BackBrokenNeck = 3
        }

        [Serializable]
        public class ProcessedHorrorFigureMaps
        {
            public HorrorFigurePose pose;
            public int width;
            public int height;
            public Texture2D albedoAlphaTex;
            public Texture2D depthHeightTex;
            public Texture2D normalMapTex;
            public Texture2D aoRimTranslucencyTex;
            public Mesh displacedReliefMesh;
        }

        private static readonly Dictionary<HorrorFigurePose, ProcessedHorrorFigureMaps> CachedMaps =
            new Dictionary<HorrorFigurePose, ProcessedHorrorFigureMaps>();

        private const string PathConceptX = "Assets/_Project/Prefabs/Personajes/Conceptos/Concept_Terror_Espectro_Velo.png";
        private const string PathConceptY = "Assets/_Project/Prefabs/Personajes/Conceptos/Concept_Terror_Marioneta_Rota.png";

        public static ProcessedHorrorFigureMaps GetOrBuildFigureMaps(HorrorFigurePose pose, float meshHeightMeters = 1.72f, float reliefDepthMeters = 0.22f)
        {
            if (CachedMaps.TryGetValue(pose, out ProcessedHorrorFigureMaps existing) &&
                existing != null &&
                existing.albedoAlphaTex != null &&
                existing.displacedReliefMesh != null)
            {
                return existing;
            }

            bool isSpectreX = (pose == HorrorFigurePose.SpectreX_Frontal || pose == HorrorFigurePose.SpectreX_Profile34);
            string relPath = isSpectreX ? PathConceptX : PathConceptY;
            string fullPath = Path.Combine(Directory.GetCurrentDirectory(), relPath.Replace('/', Path.DirectorySeparatorChar));

            Texture2D rawSheet = LoadRawPngFromDisk(fullPath);
            if (rawSheet == null)
            {
                Debug.LogWarning("[HorrorConceptTextureProcessor] No se encontró la hoja conceptual en: " + fullPath);
                return null;
            }

            RectInt crop;
            switch (pose)
            {
                case HorrorFigurePose.SpectreX_Frontal:
                    crop = new RectInt(472, 10, 432, 748);
                    break;
                case HorrorFigurePose.SpectreX_Profile34:
                    crop = new RectInt(935, 10, 400, 748);
                    break;
                case HorrorFigurePose.MarionetteY_Frontal:
                    crop = new RectInt(144, 44, 432, 670);
                    break;
                default:
                    crop = new RectInt(796, 44, 420, 670);
                    break;
            }

            ProcessedHorrorFigureMaps built = BuildMapsFromCrop(rawSheet, crop, pose, isSpectreX, meshHeightMeters, reliefDepthMeters);
            Destroy(rawSheet);

            CachedMaps[pose] = built;
            return built;
        }

        private static Texture2D LoadRawPngFromDisk(string fullPath)
        {
            if (!File.Exists(fullPath)) return null;
            byte[] bytes = File.ReadAllBytes(fullPath);
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
            if (!ImageConversion.LoadImage(tex, bytes, false))
            {
                Destroy(tex);
                return null;
            }
            return tex;
        }

        private static ProcessedHorrorFigureMaps BuildMapsFromCrop(
            Texture2D sheet,
            RectInt topLeftCrop,
            HorrorFigurePose pose,
            bool isSpectreX,
            float meshHeightMeters,
            float reliefDepthMeters)
        {
            int sheetW = sheet.width;
            int sheetH = sheet.height;
            Color32[] sheetPixels = sheet.GetPixels32();

            int w = topLeftCrop.width;
            int h = topLeftCrop.height;

            // Nota: trabajamos en coordenadas de imagen top-down (y = 0 arriba, y = h-1 abajo) para coincidir con los recortes
            float[,] rArr = new float[w, h];
            float[,] gArr = new float[w, h];
            float[,] bArr = new float[w, h];

            for (int y = 0; y < h; y++)
            {
                int srcYTopDown = Mathf.Clamp(topLeftCrop.y + y, 0, sheetH - 1);
                int unityY = (sheetH - 1) - srcYTopDown;
                int rowOffset = unityY * sheetW;

                for (int x = 0; x < w; x++)
                {
                    int srcX = Mathf.Clamp(topLeftCrop.x + x, 0, sheetW - 1);
                    Color32 c = sheetPixels[rowOffset + srcX];
                    rArr[x, y] = c.r / 255f;
                    gArr[x, y] = c.g / 255f;
                    bArr[x, y] = c.b / 255f;
                }
            }

            if (!isSpectreX)
            {
                RemoveCalloutAndGridLinesY(rArr, gArr, bArr, w, h);
            }

            float[,] alpha = isSpectreX
                ? SegmentSpectreX(rArr, gArr, bArr, w, h)
                : SegmentMarionetaY(rArr, gArr, bArr, w, h);

            DespillForegroundColors(rArr, gArr, bArr, alpha, w, h, isSpectreX);

            float[,] depth = ComputeVolumetricDepthMap(rArr, gArr, bArr, alpha, w, h);

            ComputeNormalMap(depth, alpha, w, h, isSpectreX ? 5.2f : 4.8f, out float[,] nxArr, out float[,] nyArr, out float[,] nzArr);
            ComputeAORimTranslucency(rArr, gArr, bArr, depth, alpha, nxArr, nyArr, nzArr, w, h, out float[,] aoArr, out float[,] rimArr, out float[,] transArr);

            Texture2D albedoAlphaTex = new Texture2D(w, h, TextureFormat.RGBA32, true, false)
            {
                name = pose + "_AlbedoAlpha",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Texture2D depthHeightTex = new Texture2D(w, h, TextureFormat.RGBA32, false, true)
            {
                name = pose + "_DepthHeight",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Texture2D normalMapTex = new Texture2D(w, h, TextureFormat.RGBA32, true, true)
            {
                name = pose + "_NormalMap",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Texture2D aoRimTex = new Texture2D(w, h, TextureFormat.RGBA32, true, true)
            {
                name = pose + "_AORimMask",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color32[] albedoColors = new Color32[w * h];
            Color32[] depthColors = new Color32[w * h];
            Color32[] normalColors = new Color32[w * h];
            Color32[] maskColors = new Color32[w * h];

            for (int y = 0; y < h; y++)
            {
                int unityY = (h - 1) - y;
                int rowIdx = unityY * w;
                for (int x = 0; x < w; x++)
                {
                    int idx = rowIdx + x;
                    byte aByte = ToByte(alpha[x, y]);
                    byte dByte = ToByte(depth[x, y]);

                    albedoColors[idx] = new Color32(
                        ToByte(rArr[x, y]),
                        ToByte(gArr[x, y]),
                        ToByte(bArr[x, y]),
                        aByte);

                    depthColors[idx] = new Color32(dByte, dByte, dByte, aByte);

                    normalColors[idx] = new Color32(
                        ToByte(0.5f + 0.5f * nxArr[x, y]),
                        ToByte(0.5f + 0.5f * nyArr[x, y]),
                        ToByte(0.5f + 0.5f * nzArr[x, y]),
                        dByte);

                    maskColors[idx] = new Color32(
                        ToByte(aoArr[x, y]),
                        ToByte(rimArr[x, y]),
                        ToByte(transArr[x, y]),
                        aByte);
                }
            }

            albedoAlphaTex.SetPixels32(albedoColors);
            albedoAlphaTex.Apply(true, false);

            depthHeightTex.SetPixels32(depthColors);
            depthHeightTex.Apply(false, false);

            normalMapTex.SetPixels32(normalColors);
            normalMapTex.Apply(true, false);

            aoRimTex.SetPixels32(maskColors);
            aoRimTex.Apply(true, false);

            float aspect = (float)w / h;
            Mesh reliefMesh = BuildDisplacedReliefMesh(
                pose.ToString(),
                depth,
                nxArr,
                nyArr,
                nzArr,
                alpha,
                w,
                h,
                meshHeightMeters * aspect,
                meshHeightMeters,
                reliefDepthMeters,
                48,
                80);

            return new ProcessedHorrorFigureMaps
            {
                pose = pose,
                width = w,
                height = h,
                albedoAlphaTex = albedoAlphaTex,
                depthHeightTex = depthHeightTex,
                normalMapTex = normalMapTex,
                aoRimTranslucencyTex = aoRimTex,
                displacedReliefMesh = reliefMesh
            };
        }

        /// <summary>
        /// Construye una malla 3D subdividida (cols x rows) cuyos vértices se desplazan físicamente en -Z/+Z
        /// según el mapa de profundidad volumétrico y cuyas normales se calculan desde el relieve 3D.
        /// </summary>
        public static Mesh BuildDisplacedReliefMesh(
            string name,
            float[,] depthTopDown,
            float[,] nxTopDown,
            float[,] nyTopDown,
            float[,] nzTopDown,
            float[,] alphaTopDown,
            int texW,
            int texH,
            float widthMeters,
            float heightMeters,
            float maxDisplacementMeters,
            int gridCols = 48,
            int gridRows = 80)
        {
            Mesh mesh = new Mesh
            {
                name = "Mesh_HorrorRelief_" + name
            };

            int vCols = gridCols + 1;
            int vRows = gridRows + 1;
            int vertCount = vCols * vRows;

            Vector3[] vertices = new Vector3[vertCount];
            Vector3[] normals = new Vector3[vertCount];
            Vector4[] tangents = new Vector4[vertCount];
            Vector2[] uvs = new Vector2[vertCount];
            Color[] colors = new Color[vertCount];

            for (int ry = 0; ry < vRows; ry++)
            {
                float v = (float)ry / gridRows; // 0 abajo (pies), 1 arriba (cabeza)
                int imgY = Mathf.Clamp(Mathf.RoundToInt((1f - v) * (texH - 1)), 0, texH - 1);

                for (int cx = 0; cx < vCols; cx++)
                {
                    float u = (float)cx / gridCols;
                    int imgX = Mathf.Clamp(Mathf.RoundToInt(u * (texW - 1)), 0, texW - 1);

                    float d = depthTopDown[imgX, imgY];
                    float a = alphaTopDown[imgX, imgY];

                    // Ligera curvatura cilíndrica envolvente + relieve anatómico real hacia el observador (-Z en local)
                    float archCurve = (1f - Mathf.Pow((u - 0.5f) * 2f, 2f)) * 0.045f;
                    float zOffset = -(d * maxDisplacementMeters + archCurve * a);

                    float xPos = (u - 0.5f) * widthMeters;
                    float yPos = v * heightMeters;

                    int vIdx = ry * vCols + cx;
                    vertices[vIdx] = new Vector3(xPos, yPos, zOffset);
                    uvs[vIdx] = new Vector2(u, v);

                    Vector3 n = new Vector3(nxTopDown[imgX, imgY], nyTopDown[imgX, imgY], -nzTopDown[imgX, imgY]).normalized;
                    normals[vIdx] = n;
                    tangents[vIdx] = new Vector4(1f, 0f, 0f, -1f);
                    colors[vIdx] = new Color(d, a, 1f, a);
                }
            }

            List<int> tris = new List<int>(gridCols * gridRows * 6);
            for (int ry = 0; ry < gridRows; ry++)
            {
                for (int cx = 0; cx < gridCols; cx++)
                {
                    int i00 = ry * vCols + cx;
                    int i10 = i00 + 1;
                    int i01 = (ry + 1) * vCols + cx;
                    int i11 = i01 + 1;

                    // Omitir quads que sean 100% fondo transparente para ahorrar fillrate y evitar bordes fantasma
                    float maxQuadAlpha = Mathf.Max(
                        Mathf.Max(colors[i00].a, colors[i10].a),
                        Mathf.Max(colors[i01].a, colors[i11].a));
                    if (maxQuadAlpha <= 0.005f) continue;

                    tris.Add(i00);
                    tris.Add(i01);
                    tris.Add(i10);

                    tris.Add(i10);
                    tris.Add(i01);
                    tris.Add(i11);
                }
            }

            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.tangents = tangents;
            mesh.uv = uvs;
            mesh.colors = colors;
            mesh.triangles = tris.ToArray();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void RemoveCalloutAndGridLinesY(float[,] r, float[,] g, float[,] b, int w, int h)
        {
            float[,] rCopy = (float[,])r.Clone();
            float[,] gCopy = (float[,])g.Clone();
            float[,] bCopy = (float[,])b.Clone();

            for (int pass = 0; pass < 3; pass++)
            {
                for (int y = 4; y < h - 4; y++)
                {
                    for (int x = 4; x < w - 4; x++)
                    {
                        float lum = 0.299f * r[x, y] + 0.587f * g[x, y] + 0.114f * b[x, y];
                        float sat = Mathf.Max(r[x, y], Mathf.Max(g[x, y], b[x, y])) - Mathf.Min(r[x, y], Mathf.Min(g[x, y], b[x, y]));

                        if (sat < 0.045f)
                        {
                            float lumU = 0.299f * r[x, y - 4] + 0.587f * g[x, y - 4] + 0.114f * b[x, y - 4];
                            float lumD = 0.299f * r[x, y + 4] + 0.587f * g[x, y + 4] + 0.114f * b[x, y + 4];
                            float lumL = 0.299f * r[x - 4, y] + 0.587f * g[x - 4, y] + 0.114f * b[x - 4, y];
                            float lumR = 0.299f * r[x + 4, y] + 0.587f * g[x + 4, y] + 0.114f * b[x + 4, y];

                            bool horizSpike = (lum - lumU > 0.035f && lum - lumD > 0.035f && Mathf.Abs(lumU - lumD) < 0.04f);
                            bool vertSpike = (lum - lumL > 0.035f && lum - lumR > 0.035f && Mathf.Abs(lumL - lumR) < 0.04f);

                            if (horizSpike)
                            {
                                rCopy[x, y] = 0.5f * (r[x, y - 4] + r[x, y + 4]);
                                gCopy[x, y] = 0.5f * (g[x, y - 4] + g[x, y + 4]);
                                bCopy[x, y] = 0.5f * (b[x, y - 4] + b[x, y + 4]);
                            }
                            else if (vertSpike)
                            {
                                rCopy[x, y] = 0.5f * (r[x - 4, y] + r[x + 4, y]);
                                gCopy[x, y] = 0.5f * (g[x - 4, y] + g[x + 4, y]);
                                bCopy[x, y] = 0.5f * (b[x - 4, y] + b[x + 4, y]);
                            }
                        }
                    }
                }
                Array.Copy(rCopy, r, r.Length);
                Array.Copy(gCopy, g, g.Length);
                Array.Copy(bCopy, b, b.Length);
            }
        }

        private static float[,] SegmentSpectreX(float[,] r, float[,] g, float[,] b, int w, int h)
        {
            bool[,] isBg = new bool[w, h];
            Queue<Vector2Int> q = new Queue<Vector2Int>();

            for (int x = 0; x < w; x++)
            {
                q.Enqueue(new Vector2Int(x, 0)); isBg[x, 0] = true;
                q.Enqueue(new Vector2Int(x, h - 1)); isBg[x, h - 1] = true;
            }
            for (int y = 0; y < h; y++)
            {
                q.Enqueue(new Vector2Int(0, y)); isBg[0, y] = true;
                q.Enqueue(new Vector2Int(w - 1, y)); isBg[w - 1, y] = true;
            }

            int[] dx = { -1, 1, 0, 0, -1, 1, -1, 1 };
            int[] dy = { 0, 0, -1, 1, -1, -1, 1, 1 };

            while (q.Count > 0)
            {
                Vector2Int p = q.Dequeue();
                for (int d = 0; d < 8; d++)
                {
                    int nx = p.x + dx[d];
                    int ny = p.y + dy[d];
                    if (nx < 0 || nx >= w || ny < 0 || ny >= h || isBg[nx, ny]) continue;

                    float pr = r[nx, ny];
                    float pg = g[nx, ny];
                    float pb = b[nx, ny];
                    float lum = 0.299f * pr + 0.587f * pg + 0.114f * pb;
                    float blueBias = pb - pr;

                    bool looksLikeSmokeBg = (lum < 0.22f && blueBias > 0.008f) || (lum < 0.105f && blueBias > -0.005f);
                    if (looksLikeSmokeBg)
                    {
                        isBg[nx, ny] = true;
                        q.Enqueue(new Vector2Int(nx, ny));
                    }
                }
            }

            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    if (isBg[x, y]) continue;
                    float pr = r[x, y];
                    float pg = g[x, y];
                    float pb = b[x, y];
                    float lum = 0.299f * pr + 0.587f * pg + 0.114f * pb;
                    float blueBias = pb - pr;
                    if (lum < 0.19f && blueBias > 0.022f)
                    {
                        isBg[x, y] = true;
                    }
                }
            }

            float[,] alpha = new float[w, h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (isBg[x, y])
                    {
                        alpha[x, y] = 0f;
                    }
                    else
                    {
                        float pr = r[x, y];
                        float pg = g[x, y];
                        float pb = b[x, y];
                        float lum = 0.299f * pr + 0.587f * pg + 0.114f * pb;
                        float warmth = pr - pb;
                        float rawA = Mathf.Clamp01((lum - 0.11f) * 4.5f + Mathf.Clamp01(warmth * 8.0f));
                        alpha[x, y] = Mathf.Max(0.25f, rawA);
                    }
                }
            }

            return SmoothAlphaEdges(alpha, w, h);
        }

        private static float[,] SegmentMarionetaY(float[,] r, float[,] g, float[,] b, int w, int h)
        {
            float[,] bgLumModel = new float[w, h];
            for (int y = 0; y < h; y++)
            {
                float leftBg = 0f, rightBg = 0f;
                int cnt = 0;
                for (int k = 0; k < 14; k++)
                {
                    leftBg += 0.299f * r[k, y] + 0.587f * g[k, y] + 0.114f * b[k, y];
                    rightBg += 0.299f * r[w - 1 - k, y] + 0.587f * g[w - 1 - k, y] + 0.114f * b[w - 1 - k, y];
                    cnt++;
                }
                leftBg /= cnt;
                rightBg /= cnt;

                float topCenterSpot = 0f;
                if (y < h * 0.45f)
                {
                    float topMid = 0.299f * r[w / 2, 2] + 0.587f * g[w / 2, 2] + 0.114f * b[w / 2, 2];
                    float baseSide = 0.5f * (leftBg + rightBg);
                    topCenterSpot = Mathf.Max(0f, topMid - baseSide) * (1f - (y / (h * 0.45f)));
                }

                for (int x = 0; x < w; x++)
                {
                    float t = (float)x / (w - 1);
                    float linearBg = (1f - t) * leftBg + t * rightBg;
                    float centerBell = Mathf.Exp(-Mathf.Pow((t - 0.5f) / 0.28f, 2f));
                    bgLumModel[x, y] = linearBg + topCenterSpot * centerBell;
                }
            }

            float[,] gradMag = new float[w, h];
            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    float gx = (r[x + 1, y] - r[x - 1, y]) + (g[x + 1, y] - g[x - 1, y]);
                    float gy = (r[x, y + 1] - r[x, y - 1]) + (g[x, y + 1] - g[x, y - 1]);
                    gradMag[x, y] = Mathf.Sqrt(gx * gx + gy * gy) * 0.5f;
                }
            }

            bool[,] isBg = new bool[w, h];
            Queue<Vector2Int> q = new Queue<Vector2Int>();

            for (int x = 0; x < w; x++)
            {
                q.Enqueue(new Vector2Int(x, 0)); isBg[x, 0] = true;
                q.Enqueue(new Vector2Int(x, h - 1)); isBg[x, h - 1] = true;
            }
            for (int y = 0; y < h; y++)
            {
                q.Enqueue(new Vector2Int(0, y)); isBg[0, y] = true;
                q.Enqueue(new Vector2Int(w - 1, y)); isBg[w - 1, y] = true;
            }

            int[] dx = { -1, 1, 0, 0, -1, 1, -1, 1 };
            int[] dy = { 0, 0, -1, 1, -1, -1, 1, 1 };

            while (q.Count > 0)
            {
                Vector2Int p = q.Dequeue();
                float curLum = 0.299f * r[p.x, p.y] + 0.587f * g[p.x, p.y] + 0.114f * b[p.x, p.y];

                for (int d = 0; d < 8; d++)
                {
                    int nx = p.x + dx[d];
                    int ny = p.y + dy[d];
                    if (nx < 0 || nx >= w || ny < 0 || ny >= h || isBg[nx, ny]) continue;

                    float pr = r[nx, ny];
                    float pg = g[nx, ny];
                    float pb = b[nx, ny];
                    float lum = 0.299f * pr + 0.587f * pg + 0.114f * pb;
                    float sat = Mathf.Max(pr, Mathf.Max(pg, pb)) - Mathf.Min(pr, Mathf.Min(pg, pb));
                    float redWarmth = pr - pb;

                    float diffFromModel = Mathf.Abs(lum - bgLumModel[nx, ny]);
                    float stepDiff = Mathf.Abs(lum - curLum);

                    bool isLeftForearmZone = (nx < 98 && ny >= 118 && ny <= 192 && gradMag[nx, ny] > 0.036f);
                    bool isGreyWall = !isLeftForearmZone &&
                                      sat < 0.046f &&
                                      redWarmth < 0.038f &&
                                      stepDiff < 0.048f &&
                                      gradMag[nx, ny] < 0.072f &&
                                      diffFromModel < 0.24f &&
                                      lum > 0.11f;

                    if (isGreyWall)
                    {
                        isBg[nx, ny] = true;
                        q.Enqueue(new Vector2Int(nx, ny));
                    }
                }
            }

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool isPerimeterTextZone =
                        (x < 85 && y > 170 && y < 230) ||
                        (x > w - 38 && y > 375 && y < 465) ||
                        (x > w - 35 && y < 145) ||
                        (x < 125 && y > h - 135) ||
                        (y < 18);
                    if (isPerimeterTextZone)
                    {
                        isBg[x, y] = true;
                        continue;
                    }

                    if (isBg[x, y] || x < 2 || x >= w - 2 || y < 2 || y >= h - 2) continue;

                    float pr = r[x, y];
                    float pg = g[x, y];
                    float pb = b[x, y];
                    float lum = 0.299f * pr + 0.587f * pg + 0.114f * pb;
                    float sat = Mathf.Max(pr, Mathf.Max(pg, pb)) - Mathf.Min(pr, Mathf.Min(pg, pb));
                    float diffFromModel = Mathf.Abs(lum - bgLumModel[x, y]);

                    bool isProtectedBodyZone =
                        (y > 38 && y < 195 && x > 112 && x < 258) ||
                        (x < 105 && y >= 115 && y <= 192);
                    if (!isProtectedBodyZone && sat < 0.036f && (pr - pb) < 0.028f && diffFromModel < 0.19f && gradMag[x, y] < 0.042f && lum > 0.17f && lum < 0.72f)
                    {
                        isBg[x, y] = true;
                    }
                }
            }

            float[,] alpha = new float[w, h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    alpha[x, y] = isBg[x, y] ? 0f : 1f;
                }
            }

            KeepLargestConnectedComponent(alpha, w, h);
            CleanSmallIslandsAndHoles(alpha, w, h);
            return SmoothAlphaEdges(alpha, w, h);
        }

        private static void KeepLargestConnectedComponent(float[,] alpha, int w, int h)
        {
            int[,] labels = new int[w, h];
            int currentLabel = 0;
            int bestLabel = -1;
            int bestCount = 0;

            int[] dx = { -1, 1, 0, 0, -1, 1, -1, 1 };
            int[] dy = { 0, 0, -1, 1, -1, -1, 1, 1 };

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (alpha[x, y] > 0.5f && labels[x, y] == 0)
                    {
                        currentLabel++;
                        int count = 0;
                        Queue<Vector2Int> q = new Queue<Vector2Int>();
                        q.Enqueue(new Vector2Int(x, y));
                        labels[x, y] = currentLabel;

                        while (q.Count > 0)
                        {
                            Vector2Int p = q.Dequeue();
                            count++;
                            for (int d = 0; d < 8; d++)
                            {
                                int nx = p.x + dx[d];
                                int ny = p.y + dy[d];
                                if (nx >= 0 && nx < w && ny >= 0 && ny < h && alpha[nx, ny] > 0.5f && labels[nx, ny] == 0)
                                {
                                    labels[nx, ny] = currentLabel;
                                    q.Enqueue(new Vector2Int(nx, ny));
                                }
                            }
                        }

                        if (count > bestCount)
                        {
                            bestCount = count;
                            bestLabel = currentLabel;
                        }
                    }
                }
            }

            if (bestLabel > 0)
            {
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        if (labels[x, y] != bestLabel)
                        {
                            alpha[x, y] = 0f;
                        }
                    }
                }
            }
        }

        private static void CleanSmallIslandsAndHoles(float[,] alpha, int w, int h)
        {
            float[,] temp = (float[,])alpha.Clone();
            for (int y = 2; y < h - 2; y++)
            {
                for (int x = 2; x < w - 2; x++)
                {
                    int fgCount = 0;
                    for (int dy = -2; dy <= 2; dy++)
                    {
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            if (temp[x + dx, y + dy] > 0.5f) fgCount++;
                        }
                    }
                    if (temp[x, y] < 0.5f && fgCount >= 18) alpha[x, y] = 1f;
                    else if (temp[x, y] > 0.5f && fgCount <= 5) alpha[x, y] = 0f;
                }
            }
        }

        private static float[,] SmoothAlphaEdges(float[,] alpha, int w, int h)
        {
            float[,] outA = new float[w, h];
            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    float sum = alpha[x, y] * 4f
                              + (alpha[x - 1, y] + alpha[x + 1, y] + alpha[x, y - 1] + alpha[x, y + 1]) * 1.5f
                              + (alpha[x - 1, y - 1] + alpha[x + 1, y - 1] + alpha[x - 1, y + 1] + alpha[x + 1, y + 1]) * 0.75f;
                    float avg = sum / 13f;
                    outA[x, y] = alpha[x, y] < 0.05f ? 0f : Mathf.Clamp01(avg);
                }
            }
            return outA;
        }

        private static void DespillForegroundColors(float[,] r, float[,] g, float[,] b, float[,] alpha, int w, int h, bool isSpectreX)
        {
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float a = alpha[x, y];
                    if (a <= 0.001f)
                    {
                        r[x, y] = 0f; g[x, y] = 0f; b[x, y] = 0f;
                        continue;
                    }
                    if (isSpectreX && b[x, y] > r[x, y] && a < 0.85f)
                    {
                        b[x, y] = 0.5f * (b[x, y] + r[x, y]);
                    }
                }
            }
        }

        private static float[,] ComputeVolumetricDepthMap(float[,] r, float[,] g, float[,] b, float[,] alpha, int w, int h)
        {
            float[,] dist = new float[w, h];
            const float inf = 9999f;

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    dist[x, y] = alpha[x, y] > 0.12f ? inf : 0f;
                }
            }

            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    if (dist[x, y] == 0f) continue;
                    float d = dist[x, y];
                    d = Mathf.Min(d, dist[x - 1, y] + 1f);
                    d = Mathf.Min(d, dist[x, y - 1] + 1f);
                    d = Mathf.Min(d, dist[x - 1, y - 1] + 1.414f);
                    d = Mathf.Min(d, dist[x + 1, y - 1] + 1.414f);
                    dist[x, y] = d;
                }
            }

            for (int y = h - 2; y >= 1; y--)
            {
                for (int x = w - 2; x >= 1; x--)
                {
                    if (dist[x, y] == 0f) continue;
                    float d = dist[x, y];
                    d = Mathf.Min(d, dist[x + 1, y] + 1f);
                    d = Mathf.Min(d, dist[x, y + 1] + 1f);
                    d = Mathf.Min(d, dist[x + 1, y + 1] + 1.414f);
                    d = Mathf.Min(d, dist[x - 1, y + 1] + 1.414f);
                    dist[x, y] = d;
                }
            }

            float[,] depth = new float[w, h];
            for (int y = 0; y < h; y++)
            {
                float rowMax = 12f;
                for (int x = 0; x < w; x++)
                {
                    if (dist[x, y] > rowMax) rowMax = dist[x, y];
                }
                float normDenom = Mathf.Min(46f, Mathf.Max(14f, rowMax * 0.85f));

                for (int x = 0; x < w; x++)
                {
                    if (alpha[x, y] <= 0.02f)
                    {
                        depth[x, y] = 0f;
                        continue;
                    }

                    float t = Mathf.Clamp01(dist[x, y] / normDenom);
                    float dome = Mathf.Sqrt(Mathf.Max(0f, 1f - (1f - t) * (1f - t)));
                    float lum = 0.299f * r[x, y] + 0.587f * g[x, y] + 0.114f * b[x, y];

                    float cavitySink = 0f;
                    if (lum < 0.12f && t > 0.25f)
                    {
                        cavitySink = (0.12f - lum) * 2.2f;
                    }

                    float combined = dome * 0.64f + lum * 0.36f - cavitySink;
                    depth[x, y] = Mathf.Clamp01(combined) * Mathf.Clamp01(alpha[x, y] * 1.5f);
                }
            }

            float[,] smoothed = new float[w, h];
            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    float s = depth[x, y] * 4f
                            + (depth[x - 1, y] + depth[x + 1, y] + depth[x, y - 1] + depth[x, y + 1]) * 1.5f
                            + (depth[x - 1, y - 1] + depth[x + 1, y - 1] + depth[x - 1, y + 1] + depth[x + 1, y + 1]) * 0.5f;
                    smoothed[x, y] = s / 12f;
                }
            }
            return smoothed;
        }

        private static void ComputeNormalMap(
            float[,] depth,
            float[,] alpha,
            int w,
            int h,
            float strength,
            out float[,] nxOut,
            out float[,] nyOut,
            out float[,] nzOut)
        {
            nxOut = new float[w, h];
            nyOut = new float[w, h];
            nzOut = new float[w, h];

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    if (x == 0 || x == w - 1 || y == 0 || y == h - 1 || alpha[x, y] <= 0.01f)
                    {
                        nxOut[x, y] = 0f;
                        nyOut[x, y] = 0f;
                        nzOut[x, y] = 1f;
                        continue;
                    }

                    float tl = depth[x - 1, y - 1];
                    float tc = depth[x, y - 1];
                    float tr = depth[x + 1, y - 1];
                    float ml = depth[x - 1, y];
                    float mr = depth[x + 1, y];
                    float bl = depth[x - 1, y + 1];
                    float bc = depth[x, y + 1];
                    float br = depth[x + 1, y + 1];

                    float dX = ((tr + 3f * mr + br) - (tl + 3f * ml + bl)) * strength;
                    float dY = ((tl + 3f * tc + tr) - (bl + 3f * bc + br)) * strength;

                    float invLen = 1.0f / Mathf.Sqrt(dX * dX + dY * dY + 1.0f);
                    nxOut[x, y] = -dX * invLen;
                    nyOut[x, y] = dY * invLen;
                    nzOut[x, y] = 1.0f * invLen;
                }
            }
        }

        private static void ComputeAORimTranslucency(
            float[,] r,
            float[,] g,
            float[,] b,
            float[,] depth,
            float[,] alpha,
            float[,] nx,
            float[,] ny,
            float[,] nz,
            int w,
            int h,
            out float[,] aoOut,
            out float[,] rimOut,
            out float[,] transOut)
        {
            aoOut = new float[w, h];
            rimOut = new float[w, h];
            transOut = new float[w, h];

            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    float a = alpha[x, y];
                    if (a <= 0.01f) continue;

                    float lum = 0.299f * r[x, y] + 0.587f * g[x, y] + 0.114f * b[x, y];
                    float localAvgDepth = 0.25f * (depth[x - 1, y] + depth[x + 1, y] + depth[x, y - 1] + depth[x, y + 1]);
                    float cavity = Mathf.Max(0f, localAvgDepth - depth[x, y]) * 6.5f;

                    aoOut[x, y] = Mathf.Clamp01((0.35f + 0.65f * lum) * (1.0f - cavity));

                    float fresnel = Mathf.Pow(Mathf.Clamp01(1.0f - nz[x, y]), 0.65f);
                    rimOut[x, y] = Mathf.Clamp01(fresnel * 1.35f);

                    transOut[x, y] = Mathf.Clamp01((1.0f - depth[x, y] * 0.8f) * lum * 1.4f);
                }
            }
        }

        private static byte ToByte(float v)
        {
            int iv = Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);
            return (byte)Mathf.Clamp(iv, 0, 255);
        }
    }
}
