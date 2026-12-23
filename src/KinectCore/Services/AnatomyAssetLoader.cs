using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Media.Media3D;
using KinectCore.Models;

namespace KinectCore.Services
{
    /// <summary>
    /// Decodes the 100% offline BodyParts3D anatomy pack:
    /// - 23 quantized meshes + 26 callout labels + jawPivot from Hashem-Al-Ghaili/xray-mirror
    /// - 14 articulated post-cranial body segments packed from organui/skeleton-3d (BodyParts3D 3.0)
    /// </summary>
    public static class AnatomyAssetLoader
    {
        public static AnatomyAssetPack LoadFromDirectory(string anatomyDir)
        {
            var pack = new AnatomyAssetPack();
            if (string.IsNullOrEmpty(anatomyDir) || !Directory.Exists(anatomyDir))
            {
                return pack;
            }

            var serializer = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };

            string xrayMetaPath = Path.Combine(anatomyDir, "xray_meta.json");
            string xrayBinPath = Path.Combine(anatomyDir, "xray_head_hands.bin");
            if (File.Exists(xrayMetaPath) && File.Exists(xrayBinPath))
            {
                byte[] bin = File.ReadAllBytes(xrayBinPath);
                var root = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(xrayMetaPath));

                if (root != null)
                {
                    if (root.TryGetValue("jawPivot", out object jpObj) && jpObj is ArrayList jpArr && jpArr.Count >= 3)
                    {
                        pack.JawPivot = new Point3D(ToDouble(jpArr[0]), ToDouble(jpArr[1]), ToDouble(jpArr[2]));
                    }

                    if (root.TryGetValue("meshes", out object meshesObj) && meshesObj is ArrayList meshesArr)
                    {
                        foreach (object item in meshesArr)
                        {
                            var dict = item as Dictionary<string, object>;
                            if (dict == null) continue;
                            AnatomyMeshData mesh = DecodeQuantizedMesh(dict, bin, InferXrayLayer(GetString(dict, "name")));
                            if (mesh != null)
                            {
                                pack.HeadAndHandMeshes[mesh.Name] = mesh;
                            }
                        }
                    }

                    if (root.TryGetValue("labels", out object labelsObj) && labelsObj is ArrayList labelsArr)
                    {
                        foreach (object item in labelsArr)
                        {
                            var dict = item as Dictionary<string, object>;
                            if (dict == null) continue;
                            var pts = dict.ContainsKey("pts") ? dict["pts"] as ArrayList : null;
                            if (pts == null || pts.Count == 0) continue;
                            var p0 = pts[0] as ArrayList;
                            if (p0 == null || p0.Count < 3) continue;

                            pack.Labels.Add(new AnatomyLabel
                            {
                                Title = GetString(dict, "t"),
                                Layer = GetString(dict, "layer"),
                                FollowsJaw = ToInt(dict.ContainsKey("jaw") ? dict["jaw"] : 0) != 0,
                                AnchorX = ToDouble(p0[0]),
                                AnchorY = ToDouble(p0[1]),
                                AnchorZ = ToDouble(p0[2])
                            });
                        }
                    }
                }
            }

            string bodyMetaPath = Path.Combine(anatomyDir, "body_segments_meta.json");
            string bodyBinPath = Path.Combine(anatomyDir, "body_segments.bin");
            if (File.Exists(bodyMetaPath) && File.Exists(bodyBinPath))
            {
                byte[] bin = File.ReadAllBytes(bodyBinPath);
                var root = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(bodyMetaPath));
                if (root != null && root.TryGetValue("segments", out object segsObj) && segsObj is ArrayList segsArr)
                {
                    foreach (object item in segsArr)
                    {
                        var dict = item as Dictionary<string, object>;
                        if (dict == null) continue;
                        AnatomyMeshData mesh = DecodeQuantizedMesh(dict, bin, "body");
                        if (mesh != null)
                        {
                            mesh.BoneCount = dict.ContainsKey("boneCount") ? ToInt(dict["boneCount"]) : 1;
                            pack.BodySegmentMeshes[mesh.Name] = mesh;
                            pack.TotalBodyTriangles += mesh.TriangleCount;
                        }
                    }
                }
            }

            pack.IsLoaded = pack.HeadAndHandMeshes.Count > 0 || pack.BodySegmentMeshes.Count > 0;
            return pack;
        }

        private static AnatomyMeshData DecodeQuantizedMesh(Dictionary<string, object> meta, byte[] bin, string layer)
        {
            string name = GetString(meta, "name");
            int nv = ToInt(meta["nv"]);
            int ni = ToInt(meta["ni"]);
            int offV = ToInt(meta["offV"]);
            int offI = ToInt(meta["offI"]);

            float[] min = ToFloatArray(meta["min"] as ArrayList);
            float[] size = ToFloatArray(meta["size"] as ArrayList);
            float[] center = meta.ContainsKey("center")
                ? ToFloatArray(meta["center"] as ArrayList)
                : new float[] { min[0] + size[0] * 0.5f, min[1] + size[1] * 0.5f, min[2] + size[2] * 0.5f };
            float[] anchorA = meta.ContainsKey("anchorA") ? ToFloatArray(meta["anchorA"] as ArrayList) : null;
            float[] anchorB = meta.ContainsKey("anchorB") ? ToFloatArray(meta["anchorB"] as ArrayList) : null;

            if (offV + nv * 6 > bin.Length || offI + ni * 2 > bin.Length)
            {
                return null;
            }

            var positions = new Point3D[nv];
            for (int i = 0; i < nv; i++)
            {
                int o = offV + i * 6;
                ushort qx = BitConverter.ToUInt16(bin, o);
                ushort qy = BitConverter.ToUInt16(bin, o + 2);
                ushort qz = BitConverter.ToUInt16(bin, o + 4);

                double x = min[0] + (qx / 65535.0) * size[0];
                double y = min[1] + (qy / 65535.0) * size[1];
                double z = min[2] + (qz / 65535.0) * size[2];
                positions[i] = new Point3D(x, y, z);
            }

            var indices = new int[ni];
            for (int i = 0; i < ni; i++)
            {
                indices[i] = BitConverter.ToUInt16(bin, offI + i * 2);
            }

            return new AnatomyMeshData
            {
                Name = name,
                Layer = layer,
                VertexCount = nv,
                TriangleCount = ni / 3,
                Min = min,
                Size = size,
                Center = center,
                AnchorA = anchorA,
                AnchorB = anchorB,
                Positions = positions,
                Indices = indices
            };
        }

        private static string InferXrayLayer(string name)
        {
            if (name == "cranium" || name == "jaw") return "skull";
            if (name == "cerebrum" || name == "hindbrain") return "brain";
            if (name == "muscles") return "muscles";
            if (name == "eyes") return "eyes";
            if (name == "skin") return "outline";
            if (name.StartsWith("hand_", StringComparison.OrdinalIgnoreCase)) return "hands";
            return "skull";
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            return dict.TryGetValue(key, out object v) && v != null ? v.ToString() : string.Empty;
        }

        private static int ToInt(object o)
        {
            return Convert.ToInt32(o);
        }

        private static double ToDouble(object o)
        {
            return Convert.ToDouble(o);
        }

        private static float[] ToFloatArray(ArrayList list)
        {
            if (list == null || list.Count < 3) return new float[3];
            return new float[]
            {
                Convert.ToSingle(list[0]),
                Convert.ToSingle(list[1]),
                Convert.ToSingle(list[2])
            };
        }
    }
}
