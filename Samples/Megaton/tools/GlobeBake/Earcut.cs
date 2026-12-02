// C# port of earcut 3.0.2 (https://github.com/mapbox/earcut).
// The port follows the JavaScript source statement by statement, so that it produces the same
// triangle index sequence as the JavaScript version for the same input.
//
// ISC License
//
// Copyright (c) 2024, Mapbox
//
// Permission to use, copy, modify, and/or distribute this software for any purpose
// with or without fee is hereby granted, provided that the above copyright notice
// and this permission notice appear in all copies.
//
// THE SOFTWARE IS PROVIDED "AS IS" AND THE AUTHOR DISCLAIMS ALL WARRANTIES WITH
// REGARD TO THIS SOFTWARE INCLUDING ALL IMPLIED WARRANTIES OF MERCHANTABILITY AND
// FITNESS. IN NO EVENT SHALL THE AUTHOR BE LIABLE FOR ANY SPECIAL, DIRECT,
// INDIRECT, OR CONSEQUENTIAL DAMAGES OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS
// OF USE, DATA OR PROFITS, WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER
// TORTIOUS ACTION, ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF
// THIS SOFTWARE.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Game.GlobeBake
{
    internal static class Earcut
    {
        sealed class Node
        {
            public int I; // vertex index in coordinates array
            public double X, Y; // vertex coordinates
            public Node Prev; // previous and next vertex nodes in a polygon ring
            public Node Next;
            public int Z; // z-order curve value
            public Node PrevZ; // previous and next nodes in z-order
            public Node NextZ;
            public bool Steiner; // indicates whether this is a steiner point
        }

        public static List<int> Triangulate(double[] data, int[] holeIndices, int dim = 2)
        {
            bool hasHoles = holeIndices != null && holeIndices.Length != 0;
            int outerLen = hasHoles ? holeIndices[0] * dim : data.Length;
            Node outerNode = LinkedList(data, 0, outerLen, dim, true);
            List<int> triangles = new List<int>();

            if (outerNode == null || outerNode.Next == outerNode.Prev) return triangles;

            // In JavaScript these three are undefined unless the z-order hash is used. Only invSize is tested
            // (for truthiness), so 0 stands in for undefined.
            double minX = 0, minY = 0, invSize = 0;

            if (hasHoles) outerNode = EliminateHoles(data, holeIndices, outerNode, dim);

            // if the shape is not too simple, we'll use z-order curve hash later; calculate polygon bbox
            if (data.Length > 80 * dim)
            {
                minX = data[0];
                minY = data[1];
                double maxX = minX;
                double maxY = minY;

                for (int i = dim; i < outerLen; i += dim)
                {
                    double x = data[i];
                    double y = data[i + 1];
                    if (x < minX) minX = x;
                    if (y < minY) minY = y;
                    if (x > maxX) maxX = x;
                    if (y > maxY) maxY = y;
                }

                // minX, minY and invSize are later used to transform coords into integers for z-order calculation
                invSize = Math.Max(maxX - minX, maxY - minY);
                invSize = invSize != 0 ? 32767 / invSize : 0;
            }

            EarcutLinked(outerNode, triangles, dim, minX, minY, invSize, 0);

            return triangles;
        }

        // JavaScript truthiness of a number: false for 0, -0 and NaN.
        static bool IsTruthy(double value)
        {
            return value != 0 && !double.IsNaN(value);
        }

        // JavaScript ToInt32, which is what `value | 0` does: NaN and infinities become 0, the value is truncated
        // toward zero and then wrapped modulo 2^32 into the signed 32-bit range.
        static int ConvertToInt32(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return 0;
            value = Math.Truncate(value);
            if (value >= -2147483648.0 && value <= 2147483647.0) return (int)value;
            double wrapped = value % 4294967296.0;
            if (wrapped < 0) wrapped += 4294967296.0;
            return unchecked((int)(uint)wrapped);
        }

        // create a circular doubly linked list from polygon points in the specified winding order
        static Node LinkedList(double[] data, int start, int end, int dim, bool clockwise)
        {
            Node last = null;

            if (clockwise == (SignedArea(data, start, end, dim) > 0))
            {
                for (int i = start; i < end; i += dim) last = InsertNode(i / dim, data[i], data[i + 1], last);
            }
            else
            {
                for (int i = end - dim; i >= start; i -= dim) last = InsertNode(i / dim, data[i], data[i + 1], last);
            }

            if (last != null && Equals(last, last.Next))
            {
                RemoveNode(last);
                last = last.Next;
            }

            return last;
        }

        // eliminate colinear or duplicate points
        static Node FilterPoints(Node start, Node end = null)
        {
            if (start == null) return start;
            if (end == null) end = start;

            Node p = start;
            bool again;
            do
            {
                again = false;

                if (!p.Steiner && (Equals(p, p.Next) || Area(p.Prev, p, p.Next) == 0))
                {
                    RemoveNode(p);
                    p = end = p.Prev;
                    if (p == p.Next) break;
                    again = true;
                }
                else
                {
                    p = p.Next;
                }
            } while (again || p != end);

            return end;
        }

        // main ear slicing loop which triangulates a polygon (given as a linked list)
        static void EarcutLinked(Node ear, List<int> triangles, int dim, double minX, double minY, double invSize, int pass)
        {
            if (ear == null) return;

            // interlink polygon nodes in z-order
            if (pass == 0 && IsTruthy(invSize)) IndexCurve(ear, minX, minY, invSize);

            Node stop = ear;

            // iterate through ears, slicing them one by one
            while (ear.Prev != ear.Next)
            {
                Node prev = ear.Prev;
                Node next = ear.Next;

                if (IsTruthy(invSize) ? IsEarHashed(ear, minX, minY, invSize) : IsEar(ear))
                {
                    // cut off the triangle
                    triangles.Add(prev.I);
                    triangles.Add(ear.I);
                    triangles.Add(next.I);

                    RemoveNode(ear);

                    // skipping the next vertex leads to less sliver triangles
                    ear = next.Next;
                    stop = next.Next;

                    continue;
                }

                ear = next;

                // if we looped through the whole remaining polygon and can't find any more ears
                if (ear == stop)
                {
                    // try filtering points and slicing again
                    if (pass == 0)
                    {
                        EarcutLinked(FilterPoints(ear), triangles, dim, minX, minY, invSize, 1);
                    }
                    // if this didn't work, try curing all small self-intersections locally
                    else if (pass == 1)
                    {
                        ear = CureLocalIntersections(FilterPoints(ear), triangles);
                        EarcutLinked(ear, triangles, dim, minX, minY, invSize, 2);
                    }
                    // as a last resort, try splitting the remaining polygon into two
                    else if (pass == 2)
                    {
                        SplitEarcut(ear, triangles, dim, minX, minY, invSize);
                    }

                    break;
                }
            }
        }

        // check whether a polygon node forms a valid ear with adjacent nodes
        static bool IsEar(Node ear)
        {
            Node a = ear.Prev,
                b = ear,
                c = ear.Next;

            if (Area(a, b, c) >= 0) return false; // reflex, can't be an ear

            // now make sure we don't have other points inside the potential ear
            double ax = a.X, bx = b.X, cx = c.X, ay = a.Y, by = b.Y, cy = c.Y;

            // triangle bbox
            double x0 = Math.Min(Math.Min(ax, bx), cx),
                y0 = Math.Min(Math.Min(ay, by), cy),
                x1 = Math.Max(Math.Max(ax, bx), cx),
                y1 = Math.Max(Math.Max(ay, by), cy);

            Node p = c.Next;
            while (p != a)
            {
                if (p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1 &&
                    PointInTriangleExceptFirst(ax, ay, bx, by, cx, cy, p.X, p.Y) &&
                    Area(p.Prev, p, p.Next) >= 0) return false;
                p = p.Next;
            }

            return true;
        }

        static bool IsEarHashed(Node ear, double minX, double minY, double invSize)
        {
            Node a = ear.Prev,
                b = ear,
                c = ear.Next;

            if (Area(a, b, c) >= 0) return false; // reflex, can't be an ear

            double ax = a.X, bx = b.X, cx = c.X, ay = a.Y, by = b.Y, cy = c.Y;

            // triangle bbox
            double x0 = Math.Min(Math.Min(ax, bx), cx),
                y0 = Math.Min(Math.Min(ay, by), cy),
                x1 = Math.Max(Math.Max(ax, bx), cx),
                y1 = Math.Max(Math.Max(ay, by), cy);

            // z-order range for the current triangle bbox;
            int minZ = ZOrder(x0, y0, minX, minY, invSize),
                maxZ = ZOrder(x1, y1, minX, minY, invSize);

            Node p = ear.PrevZ,
                n = ear.NextZ;

            // look for points inside the triangle in both directions
            while (p != null && p.Z >= minZ && n != null && n.Z <= maxZ)
            {
                if (p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1 && p != a && p != c &&
                    PointInTriangleExceptFirst(ax, ay, bx, by, cx, cy, p.X, p.Y) && Area(p.Prev, p, p.Next) >= 0) return false;
                p = p.PrevZ;

                if (n.X >= x0 && n.X <= x1 && n.Y >= y0 && n.Y <= y1 && n != a && n != c &&
                    PointInTriangleExceptFirst(ax, ay, bx, by, cx, cy, n.X, n.Y) && Area(n.Prev, n, n.Next) >= 0) return false;
                n = n.NextZ;
            }

            // look for remaining points in decreasing z-order
            while (p != null && p.Z >= minZ)
            {
                if (p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1 && p != a && p != c &&
                    PointInTriangleExceptFirst(ax, ay, bx, by, cx, cy, p.X, p.Y) && Area(p.Prev, p, p.Next) >= 0) return false;
                p = p.PrevZ;
            }

            // look for remaining points in increasing z-order
            while (n != null && n.Z <= maxZ)
            {
                if (n.X >= x0 && n.X <= x1 && n.Y >= y0 && n.Y <= y1 && n != a && n != c &&
                    PointInTriangleExceptFirst(ax, ay, bx, by, cx, cy, n.X, n.Y) && Area(n.Prev, n, n.Next) >= 0) return false;
                n = n.NextZ;
            }

            return true;
        }

        // go through all polygon nodes and cure small local self-intersections
        static Node CureLocalIntersections(Node start, List<int> triangles)
        {
            Node p = start;
            do
            {
                Node a = p.Prev,
                    b = p.Next.Next;

                if (!Equals(a, b) && Intersects(a, p, p.Next, b) && LocallyInside(a, b) && LocallyInside(b, a))
                {
                    triangles.Add(a.I);
                    triangles.Add(p.I);
                    triangles.Add(b.I);

                    // remove two nodes involved
                    RemoveNode(p);
                    RemoveNode(p.Next);

                    p = start = b;
                }
                p = p.Next;
            } while (p != start);

            return FilterPoints(p);
        }

        // try splitting polygon into two and triangulate them independently
        static void SplitEarcut(Node start, List<int> triangles, int dim, double minX, double minY, double invSize)
        {
            // look for a valid diagonal that divides the polygon into two
            Node a = start;
            do
            {
                Node b = a.Next.Next;
                while (b != a.Prev)
                {
                    if (a.I != b.I && IsValidDiagonal(a, b))
                    {
                        // split the polygon in two by the diagonal
                        Node c = SplitPolygon(a, b);

                        // filter colinear points around the cuts
                        a = FilterPoints(a, a.Next);
                        c = FilterPoints(c, c.Next);

                        // run earcut on each half
                        EarcutLinked(a, triangles, dim, minX, minY, invSize, 0);
                        EarcutLinked(c, triangles, dim, minX, minY, invSize, 0);
                        return;
                    }
                    b = b.Next;
                }
                a = a.Next;
            } while (a != start);
        }

        // link every hole into the outer loop, producing a single-ring polygon without holes
        static Node EliminateHoles(double[] data, int[] holeIndices, Node outerNode, int dim)
        {
            List<Node> queue = new List<Node>();

            for (int i = 0, len = holeIndices.Length; i < len; i++)
            {
                int start = holeIndices[i] * dim;
                int end = i < len - 1 ? holeIndices[i + 1] * dim : data.Length;
                Node list = LinkedList(data, start, end, dim, false);
                if (list == list.Next) list.Steiner = true;
                queue.Add(GetLeftmost(list));
            }

            // JavaScript's Array.prototype.sort is stable and treats a NaN comparison result as 0.
            // OrderBy is stable, unlike List<T>.Sort.
            queue = queue.OrderBy(node => node, Comparer<Node>.Create((a, b) =>
            {
                double result = CompareXYSlope(a, b);
                return result < 0 ? -1 : result > 0 ? 1 : 0;
            })).ToList();

            // process holes from left to right
            for (int i = 0; i < queue.Count; i++)
            {
                outerNode = EliminateHole(queue[i], outerNode);
            }

            return outerNode;
        }

        static double CompareXYSlope(Node a, Node b)
        {
            double result = a.X - b.X;
            // when the left-most point of 2 holes meet at a vertex, sort the holes counterclockwise so that when we find
            // the bridge to the outer shell is always the point that they meet at.
            if (result == 0)
            {
                result = a.Y - b.Y;
                if (result == 0)
                {
                    double aSlope = (a.Next.Y - a.Y) / (a.Next.X - a.X);
                    double bSlope = (b.Next.Y - b.Y) / (b.Next.X - b.X);
                    result = aSlope - bSlope;
                }
            }
            return result;
        }

        // find a bridge between vertices that connects hole with an outer ring and link it
        static Node EliminateHole(Node hole, Node outerNode)
        {
            Node bridge = FindHoleBridge(hole, outerNode);
            if (bridge == null)
            {
                return outerNode;
            }

            Node bridgeReverse = SplitPolygon(bridge, hole);

            // filter collinear points around the cuts
            FilterPoints(bridgeReverse, bridgeReverse.Next);
            return FilterPoints(bridge, bridge.Next);
        }

        // David Eberly's algorithm for finding a bridge between hole and outer polygon
        static Node FindHoleBridge(Node hole, Node outerNode)
        {
            Node p = outerNode;
            double hx = hole.X;
            double hy = hole.Y;
            double qx = double.NegativeInfinity;
            Node m = null;

            // find a segment intersected by a ray from the hole's leftmost point to the left;
            // segment's endpoint with lesser x will be potential connection point
            // unless they intersect at a vertex, then choose the vertex
            if (Equals(hole, p)) return p;
            do
            {
                if (Equals(hole, p.Next)) return p.Next;
                else if (hy <= p.Y && hy >= p.Next.Y && p.Next.Y != p.Y)
                {
                    double x = p.X + (hy - p.Y) * (p.Next.X - p.X) / (p.Next.Y - p.Y);
                    if (x <= hx && x > qx)
                    {
                        qx = x;
                        m = p.X < p.Next.X ? p : p.Next;
                        if (x == hx) return m; // hole touches outer segment; pick leftmost endpoint
                    }
                }
                p = p.Next;
            } while (p != outerNode);

            if (m == null) return null;

            // look for points inside the triangle of hole point, segment intersection and endpoint;
            // if there are no points found, we have a valid connection;
            // otherwise choose the point of the minimum angle with the ray as connection point

            Node stop = m;
            double mx = m.X;
            double my = m.Y;
            double tanMin = double.PositiveInfinity;

            p = m;

            do
            {
                if (hx >= p.X && p.X >= mx && hx != p.X &&
                        PointInTriangle(hy < my ? hx : qx, hy, mx, my, hy < my ? qx : hx, hy, p.X, p.Y))
                {
                    double tan = Math.Abs(hy - p.Y) / (hx - p.X); // tangential

                    if (LocallyInside(p, hole) &&
                        (tan < tanMin || (tan == tanMin && (p.X > m.X || (p.X == m.X && SectorContainsSector(m, p))))))
                    {
                        m = p;
                        tanMin = tan;
                    }
                }

                p = p.Next;
            } while (p != stop);

            return m;
        }

        // whether sector in vertex m contains sector in vertex p in the same coordinates
        static bool SectorContainsSector(Node m, Node p)
        {
            return Area(m.Prev, m, p.Prev) < 0 && Area(p.Next, m, m.Next) < 0;
        }

        // interlink polygon nodes in z-order
        static void IndexCurve(Node start, double minX, double minY, double invSize)
        {
            Node p = start;
            do
            {
                if (p.Z == 0) p.Z = ZOrder(p.X, p.Y, minX, minY, invSize);
                p.PrevZ = p.Prev;
                p.NextZ = p.Next;
                p = p.Next;
            } while (p != start);

            p.PrevZ.NextZ = null;
            p.PrevZ = null;

            SortLinked(p);
        }

        // Simon Tatham's linked list merge sort algorithm
        // http://www.chiark.greenend.org.uk/~sgtatham/algorithms/listsort.html
        static Node SortLinked(Node list)
        {
            int numMerges;
            int inSize = 1;

            do
            {
                Node p = list;
                Node e;
                list = null;
                Node tail = null;
                numMerges = 0;

                while (p != null)
                {
                    numMerges++;
                    Node q = p;
                    int pSize = 0;
                    for (int i = 0; i < inSize; i++)
                    {
                        pSize++;
                        q = q.NextZ;
                        if (q == null) break;
                    }
                    int qSize = inSize;

                    while (pSize > 0 || (qSize > 0 && q != null))
                    {
                        if (pSize != 0 && (qSize == 0 || q == null || p.Z <= q.Z))
                        {
                            e = p;
                            p = p.NextZ;
                            pSize--;
                        }
                        else
                        {
                            e = q;
                            q = q.NextZ;
                            qSize--;
                        }

                        if (tail != null) tail.NextZ = e;
                        else list = e;

                        e.PrevZ = tail;
                        tail = e;
                    }

                    p = q;
                }

                tail.NextZ = null;
                inSize *= 2;
            } while (numMerges > 1);

            return list;
        }

        // z-order of a point given coords and inverse of the longer side of data bbox
        static int ZOrder(double xCoord, double yCoord, double minX, double minY, double invSize)
        {
            // coords are transformed into non-negative 15-bit integer range
            int x = ConvertToInt32((xCoord - minX) * invSize);
            int y = ConvertToInt32((yCoord - minY) * invSize);

            x = (x | (x << 8)) & 0x00FF00FF;
            x = (x | (x << 4)) & 0x0F0F0F0F;
            x = (x | (x << 2)) & 0x33333333;
            x = (x | (x << 1)) & 0x55555555;

            y = (y | (y << 8)) & 0x00FF00FF;
            y = (y | (y << 4)) & 0x0F0F0F0F;
            y = (y | (y << 2)) & 0x33333333;
            y = (y | (y << 1)) & 0x55555555;

            return x | (y << 1);
        }

        // find the leftmost node of a polygon ring
        static Node GetLeftmost(Node start)
        {
            Node p = start,
                leftmost = start;
            do
            {
                if (p.X < leftmost.X || (p.X == leftmost.X && p.Y < leftmost.Y)) leftmost = p;
                p = p.Next;
            } while (p != start);

            return leftmost;
        }

        // check if a point lies within a convex triangle
        static bool PointInTriangle(double ax, double ay, double bx, double by, double cx, double cy, double px, double py)
        {
            return (cx - px) * (ay - py) >= (ax - px) * (cy - py) &&
                   (ax - px) * (by - py) >= (bx - px) * (ay - py) &&
                   (bx - px) * (cy - py) >= (cx - px) * (by - py);
        }

        // check if a point lies within a convex triangle but false if its equal to the first point of the triangle
        static bool PointInTriangleExceptFirst(double ax, double ay, double bx, double by, double cx, double cy, double px, double py)
        {
            return !(ax == px && ay == py) && PointInTriangle(ax, ay, bx, by, cx, cy, px, py);
        }

        // check if a diagonal between two polygon nodes is valid (lies in polygon interior)
        static bool IsValidDiagonal(Node a, Node b)
        {
            return a.Next.I != b.I && a.Prev.I != b.I && !IntersectsPolygon(a, b) && // doesn't intersect other edges
                   (LocallyInside(a, b) && LocallyInside(b, a) && MiddleInside(a, b) && // locally visible
                    (IsTruthy(Area(a.Prev, a, b.Prev)) || IsTruthy(Area(a, b.Prev, b))) || // does not create opposite-facing sectors
                    Equals(a, b) && Area(a.Prev, a, a.Next) > 0 && Area(b.Prev, b, b.Next) > 0); // special zero-length case
        }

        // signed area of a triangle
        static double Area(Node p, Node q, Node r)
        {
            return (q.Y - p.Y) * (r.X - q.X) - (q.X - p.X) * (r.Y - q.Y);
        }

        // check if two points are equal
        static bool Equals(Node p1, Node p2)
        {
            return p1.X == p2.X && p1.Y == p2.Y;
        }

        // check if two segments intersect
        static bool Intersects(Node p1, Node q1, Node p2, Node q2)
        {
            int o1 = Sign(Area(p1, q1, p2));
            int o2 = Sign(Area(p1, q1, q2));
            int o3 = Sign(Area(p2, q2, p1));
            int o4 = Sign(Area(p2, q2, q1));

            if (o1 != o2 && o3 != o4) return true; // general case

            if (o1 == 0 && OnSegment(p1, p2, q1)) return true; // p1, q1 and p2 are collinear and p2 lies on p1q1
            if (o2 == 0 && OnSegment(p1, q2, q1)) return true; // p1, q1 and q2 are collinear and q2 lies on p1q1
            if (o3 == 0 && OnSegment(p2, p1, q2)) return true; // p2, q2 and p1 are collinear and p1 lies on p2q2
            if (o4 == 0 && OnSegment(p2, q1, q2)) return true; // p2, q2 and q1 are collinear and q1 lies on p2q2

            return false;
        }

        // for collinear points p, q, r, check if point q lies on segment pr
        static bool OnSegment(Node p, Node q, Node r)
        {
            return q.X <= Math.Max(p.X, r.X) && q.X >= Math.Min(p.X, r.X) && q.Y <= Math.Max(p.Y, r.Y) && q.Y >= Math.Min(p.Y, r.Y);
        }

        static int Sign(double num)
        {
            return num > 0 ? 1 : num < 0 ? -1 : 0;
        }

        // check if a polygon diagonal intersects any polygon segments
        static bool IntersectsPolygon(Node a, Node b)
        {
            Node p = a;
            do
            {
                if (p.I != a.I && p.Next.I != a.I && p.I != b.I && p.Next.I != b.I &&
                        Intersects(p, p.Next, a, b)) return true;
                p = p.Next;
            } while (p != a);

            return false;
        }

        // check if a polygon diagonal is locally inside the polygon
        static bool LocallyInside(Node a, Node b)
        {
            return Area(a.Prev, a, a.Next) < 0 ?
                Area(a, b, a.Next) >= 0 && Area(a, a.Prev, b) >= 0 :
                Area(a, b, a.Prev) < 0 || Area(a, a.Next, b) < 0;
        }

        // check if the middle point of a polygon diagonal is inside the polygon
        static bool MiddleInside(Node a, Node b)
        {
            Node p = a;
            bool inside = false;
            double px = (a.X + b.X) / 2;
            double py = (a.Y + b.Y) / 2;
            do
            {
                if (((p.Y > py) != (p.Next.Y > py)) && p.Next.Y != p.Y &&
                        (px < (p.Next.X - p.X) * (py - p.Y) / (p.Next.Y - p.Y) + p.X))
                    inside = !inside;
                p = p.Next;
            } while (p != a);

            return inside;
        }

        // link two polygon vertices with a bridge; if the vertices belong to the same ring, it splits polygon into two;
        // if one belongs to the outer ring and another to a hole, it merges it into a single ring
        static Node SplitPolygon(Node a, Node b)
        {
            Node a2 = CreateNode(a.I, a.X, a.Y),
                b2 = CreateNode(b.I, b.X, b.Y),
                an = a.Next,
                bp = b.Prev;

            a.Next = b;
            b.Prev = a;

            a2.Next = an;
            an.Prev = a2;

            b2.Next = a2;
            a2.Prev = b2;

            bp.Next = b2;
            b2.Prev = bp;

            return b2;
        }

        // create a node and optionally link it with previous one (in a circular doubly linked list)
        static Node InsertNode(int i, double x, double y, Node last)
        {
            Node p = CreateNode(i, x, y);

            if (last == null)
            {
                p.Prev = p;
                p.Next = p;
            }
            else
            {
                p.Next = last.Next;
                p.Prev = last;
                last.Next.Prev = p;
                last.Next = p;
            }
            return p;
        }

        static void RemoveNode(Node p)
        {
            p.Next.Prev = p.Prev;
            p.Prev.Next = p.Next;

            if (p.PrevZ != null) p.PrevZ.NextZ = p.NextZ;
            if (p.NextZ != null) p.NextZ.PrevZ = p.PrevZ;
        }

        static Node CreateNode(int i, double x, double y)
        {
            return new Node
            {
                I = i,
                X = x,
                Y = y,
                Prev = null,
                Next = null,
                Z = 0,
                PrevZ = null,
                NextZ = null,
                Steiner = false,
            };
        }

        static double SignedArea(double[] data, int start, int end, int dim)
        {
            double sum = 0;
            for (int i = start, j = end - dim; i < end; i += dim)
            {
                sum += (data[j] - data[i]) * (data[i + 1] + data[j + 1]);
                j = i;
            }
            return sum;
        }
    }
}
