using UnityEngine;

namespace Game.UnityClient.Globe
{
    /// <summary>
    /// Draws its object as a sphere of radius 1 fine enough that its outline stays round at the globe's size on the
    /// screen, as the ocean and the atmosphere need: Unity's built-in sphere shows its facets along the globe's edge.
    /// Every user shares one mesh.
    /// </summary>
    [RequireComponent(typeof(MeshFilter))]
    public sealed class FineSphere : MonoBehaviour
    {
        static Mesh s_mesh;

        void Awake()
        {
            if (s_mesh == null)
                s_mesh = CreateSphere(longitudes: 128, latitudes: 64);
            GetComponent<MeshFilter>().sharedMesh = s_mesh;
        }

        /// <summary>A UV sphere of radius 1 with outward normals.</summary>
        static Mesh CreateSphere(int longitudes, int latitudes)
        {
            Vector3[] vertices = new Vector3[(longitudes + 1) * (latitudes + 1)];
            for (int lat = 0; lat <= latitudes; lat++)
            {
                float polar = Mathf.PI * lat / latitudes;
                for (int lon = 0; lon <= longitudes; lon++)
                {
                    float azimuth = 2f * Mathf.PI * lon / longitudes;
                    vertices[lat * (longitudes + 1) + lon] = new Vector3(Mathf.Sin(polar) * Mathf.Cos(azimuth), Mathf.Cos(polar), Mathf.Sin(polar) * Mathf.Sin(azimuth));
                }
            }

            int[] triangles = new int[longitudes * latitudes * 6];
            int   next      = 0;
            for (int lat = 0; lat < latitudes; lat++)
            {
                for (int lon = 0; lon < longitudes; lon++)
                {
                    int a = lat * (longitudes + 1) + lon;
                    int b = a + longitudes + 1;
                    // Clockwise seen from outside, Unity's front face.
                    triangles[next++] = a;
                    triangles[next++] = a + 1;
                    triangles[next++] = b;
                    triangles[next++] = a + 1;
                    triangles[next++] = b + 1;
                    triangles[next++] = b;
                }
            }

            Mesh mesh = new Mesh { name = "FineSphere", hideFlags = HideFlags.DontSave };
            mesh.vertices  = vertices;
            mesh.normals   = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            mesh.UploadMeshData(markNoLongerReadable: true);
            return mesh;
        }
    }
}
