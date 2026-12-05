// bamcam-occt: reads STEP and IGES files with Open CASCADE Technology for BamCam's STEP/IGES import plugin.
//
// It runs as a program of its own, so that a file Open CASCADE cannot handle does not take BamCam down.
//
//   bamcam-occt read <file> [linear deflection] [angular deflection]
//       Writes the bodies as triangle meshes and the planar faces looking up as closed outlines to stdout (format
//       below), in millimetres, assemblies at their place.
//   bamcam-occt sample <file.step|file.iges>
//       Writes a test part (a block with a pocket and a hole) for the tests, made by Open CASCADE itself.
//   bamcam-occt version
//
// Output, one record per line, numbers with a decimal point:
//   BAMCAM-OCCT 1
//   MESH <name> <vertices> <triangles>      then "V x y z" lines and "T a b c" lines (0-based, counter-clockwise
//                                           seen from outside)
//   LOOP <z> <points>                       then "P x y bulge" lines: a closed outline at height z; the bulge belongs
//                                           to the segment from this point to the next (0 = straight)
//   WARN <text>
//   END
// Errors go to stderr, with exit code 2.

#include <BRepAdaptor_Curve.hxx>
#include <BRepAdaptor_Surface.hxx>
#include <BRepAlgoAPI_Cut.hxx>
#include <BRepMesh_IncrementalMesh.hxx>
#include <BRepPrimAPI_MakeBox.hxx>
#include <BRepPrimAPI_MakeCylinder.hxx>
#include <BRepTools_WireExplorer.hxx>
#include <BRep_Tool.hxx>
#include <GCPnts_QuasiUniformDeflection.hxx>
#include <IFSelect_ReturnStatus.hxx>
#include <IGESControl_Controller.hxx>
#include <IGESControl_Reader.hxx>
#include <IGESControl_Writer.hxx>
#include <Message.hxx>
#include <Message_Messenger.hxx>
#include <Message_PrinterOStream.hxx>
#include <Interface_Static.hxx>
#include <Poly_Triangulation.hxx>
#include <STEPControl_Reader.hxx>
#include <STEPControl_Writer.hxx>
#include <Standard_Failure.hxx>
#include <Standard_Version.hxx>
#include <TopExp_Explorer.hxx>
#include <TopoDS.hxx>
#include <TopoDS_Edge.hxx>
#include <TopoDS_Face.hxx>
#include <TopoDS_Shape.hxx>
#include <TopoDS_Wire.hxx>
#include <gp_Ax2.hxx>
#include <gp_Circ.hxx>
#include <gp_Pln.hxx>

#include <algorithm>
#include <cctype>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <exception>
#include <string>
#include <vector>

#ifdef _WIN32
#include <windows.h>
#endif

namespace
{
    const double Pi = 3.14159265358979323846;

    // The extension of a file name in lower case, without the dot.
    std::string Extension(const std::string& path)
    {
        const auto dot = path.find_last_of('.');
        if (dot == std::string::npos) return "";
        std::string ext = path.substr(dot + 1);
        std::transform(ext.begin(), ext.end(), ext.begin(), [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
        return ext;
    }

    bool IsIges(const std::string& path)
    {
        const auto ext = Extension(path);
        return ext == "igs" || ext == "iges";
    }

    [[noreturn]] void Fail(const std::string& message)
    {
        std::fprintf(stderr, "%s\n", message.c_str());
        std::exit(2);
    }

    // The whole file as one shape, in millimetres; assemblies are placed by the readers.
    TopoDS_Shape Read(const std::string& path)
    {
        if (IsIges(path))
        {
            IGESControl_Controller::Init();
            IGESControl_Reader reader;
            Interface_Static::SetCVal("xstep.cascade.unit", "MM");
            if (reader.ReadFile(path.c_str()) != IFSelect_RetDone) Fail("The IGES file could not be read.");
            reader.TransferRoots();
            return reader.OneShape();
        }
        STEPControl_Reader reader;
        Interface_Static::SetCVal("xstep.cascade.unit", "MM");
        if (reader.ReadFile(path.c_str()) != IFSelect_RetDone) Fail("The STEP file could not be read.");
        reader.TransferRoots();
        return reader.OneShape();
    }

    struct Mesh
    {
        std::vector<gp_Pnt> Vertices;
        std::vector<int> Triangles;
    };

    // The triangles of the faces of a shape (meshed before), each face turned so that its triangles face outwards.
    void AddFaces(const TopoDS_Shape& shape, Mesh& mesh)
    {
        for (TopExp_Explorer faces(shape, TopAbs_FACE); faces.More(); faces.Next())
        {
            const TopoDS_Face& face = TopoDS::Face(faces.Current());
            TopLoc_Location location;
            const Handle(Poly_Triangulation) triangulation = BRep_Tool::Triangulation(face, location);
            if (triangulation.IsNull()) continue;
            const gp_Trsf transform = location.Transformation();
            const bool reversed = face.Orientation() == TopAbs_REVERSED;
            const int first = static_cast<int>(mesh.Vertices.size());
            for (int i = 1; i <= triangulation->NbNodes(); i++) mesh.Vertices.push_back(triangulation->Node(i).Transformed(transform));
            for (int i = 1; i <= triangulation->NbTriangles(); i++)
            {
                int a, b, c;
                triangulation->Triangle(i).Get(a, b, c);
                if (reversed) std::swap(b, c);
                mesh.Triangles.push_back(first + a - 1);
                mesh.Triangles.push_back(first + b - 1);
                mesh.Triangles.push_back(first + c - 1);
            }
        }
    }

    void WriteMesh(const char* name, const Mesh& mesh)
    {
        if (mesh.Triangles.empty()) return;
        std::printf("MESH %s %d %d\n", name, static_cast<int>(mesh.Vertices.size()), static_cast<int>(mesh.Triangles.size() / 3));
        for (const auto& p : mesh.Vertices) std::printf("V %.9g %.9g %.9g\n", p.X(), p.Y(), p.Z());
        for (size_t i = 0; i < mesh.Triangles.size(); i += 3)
            std::printf("T %d %d %d\n", mesh.Triangles[i], mesh.Triangles[i + 1], mesh.Triangles[i + 2]);
    }

    struct OutlinePoint
    {
        double X, Y, Bulge;
    };

    // The points of an edge in the direction it runs in its wire, without its end point (the next edge starts there).
    // Arcs of circles in the plane stay arcs (pieces of at most a half circle, as bulges); other curves become points
    // at most the deflection off the curve.
    void AddEdge(const TopoDS_Edge& edge, TopAbs_Orientation orientation, double deflection, std::vector<OutlinePoint>& points)
    {
        BRepAdaptor_Curve curve(edge);
        double first = curve.FirstParameter();
        double last = curve.LastParameter();
        const bool reversed = orientation == TopAbs_REVERSED;
        if (curve.GetType() == GeomAbs_Circle)
        {
            const gp_Circ circle = curve.Circle();
            // Counter-clockwise seen from above when the axis of the circle points up.
            const double turn = circle.Axis().Direction().Z() >= 0 ? 1.0 : -1.0;
            const double sweep = (last - first) * turn * (reversed ? -1.0 : 1.0);
            const int pieces = std::max(1, static_cast<int>(std::ceil(std::abs(sweep) / Pi - 1e-9)));
            const double bulge = std::tan(sweep / pieces / 4);
            for (int k = 0; k < pieces; k++)
            {
                const double t = reversed ? last - (last - first) * k / pieces : first + (last - first) * k / pieces;
                const gp_Pnt p = curve.Value(t);
                points.push_back({p.X(), p.Y(), bulge});
            }
            return;
        }
        if (curve.GetType() == GeomAbs_Line)
        {
            const gp_Pnt p = curve.Value(reversed ? last : first);
            points.push_back({p.X(), p.Y(), 0});
            return;
        }
        GCPnts_QuasiUniformDeflection sampler(curve, deflection, first, last);
        if (!sampler.IsDone() || sampler.NbPoints() < 2)
        {
            const gp_Pnt p = curve.Value(reversed ? last : first);
            points.push_back({p.X(), p.Y(), 0});
            return;
        }
        const int count = sampler.NbPoints();
        for (int k = 0; k < count - 1; k++)
        {
            const gp_Pnt p = sampler.Value(reversed ? count - k : k + 1);
            points.push_back({p.X(), p.Y(), 0});
        }
    }

    // The outlines (outer and inner wires) of the planar faces that look straight up, at their height: the floors of
    // pockets and the tops of the part, for 2D operations.
    int WriteOutlines(const TopoDS_Shape& shape, double deflection)
    {
        int count = 0;
        for (TopExp_Explorer faces(shape, TopAbs_FACE); faces.More(); faces.Next())
        {
            const TopoDS_Face& face = TopoDS::Face(faces.Current());
            BRepAdaptor_Surface surface(face);
            if (surface.GetType() != GeomAbs_Plane) continue;
            const gp_Pln plane = surface.Plane();
            gp_Dir normal = plane.Axis().Direction();
            if (face.Orientation() == TopAbs_REVERSED) normal.Reverse();
            if (normal.Z() < 0.9999) continue;
            const double z = plane.Location().Z();
            for (TopExp_Explorer wires(face, TopAbs_WIRE); wires.More(); wires.Next())
            {
                std::vector<OutlinePoint> points;
                for (BRepTools_WireExplorer edges(TopoDS::Wire(wires.Current()), face); edges.More(); edges.Next())
                {
                    if (BRep_Tool::Degenerated(edges.Current())) continue;
                    AddEdge(edges.Current(), edges.Orientation(), deflection, points);
                }
                if (points.size() < 2) continue;
                std::printf("LOOP %.9g %d\n", z, static_cast<int>(points.size()));
                for (const auto& p : points) std::printf("P %.9g %.9g %.9g\n", p.X, p.Y, p.Bulge);
                count++;
            }
        }
        return count;
    }

    int ReadCommand(const std::string& path, double linear, double angular)
    {
        const TopoDS_Shape shape = Read(path);
        if (shape.IsNull()) Fail("The file holds no shapes Open CASCADE can use.");
        BRepMesh_IncrementalMesh mesher(shape, linear, Standard_False, angular, Standard_True);

        std::printf("BAMCAM-OCCT 1\n");
        // Each solid a mesh of its own; faces that belong to no solid (surfaces) together in one more.
        int solids = 0;
        for (TopExp_Explorer explorer(shape, TopAbs_SOLID); explorer.More(); explorer.Next())
        {
            Mesh mesh;
            AddFaces(explorer.Current(), mesh);
            const std::string name = "Solid" + std::to_string(++solids);
            WriteMesh(name.c_str(), mesh);
        }
        Mesh loose;
        for (TopExp_Explorer explorer(shape, TopAbs_FACE, TopAbs_SOLID); explorer.More(); explorer.Next())
            AddFaces(explorer.Current(), loose);
        WriteMesh("Surfaces", loose);
        if (solids == 0 && loose.Triangles.empty()) std::printf("WARN No faces could be meshed.\n");
        WriteOutlines(shape, linear);
        std::printf("END\n");
        return 0;
    }

    int SampleCommand(const std::string& path)
    {
        // A block 80 × 50 × 20 with a pocket 30 × 20, 5 deep, and a hole of diameter 12 through it.
        TopoDS_Shape part = BRepPrimAPI_MakeBox(80, 50, 20).Shape();
        part = BRepAlgoAPI_Cut(part, BRepPrimAPI_MakeBox(gp_Pnt(10, 15, 15), 30, 20, 10).Shape()).Shape();
        part = BRepAlgoAPI_Cut(part, BRepPrimAPI_MakeCylinder(gp_Ax2(gp_Pnt(60, 25, -1), gp_Dir(0, 0, 1)), 6, 30).Shape()).Shape();
        if (IsIges(path))
        {
            IGESControl_Controller::Init();
            IGESControl_Writer writer("MM", 0);
            writer.AddShape(part);
            writer.ComputeModel();
            if (!writer.Write(path.c_str())) Fail("The IGES sample could not be written.");
            return 0;
        }
        STEPControl_Writer writer;
        if (writer.Transfer(part, STEPControl_AsIs) != IFSelect_RetDone) Fail("The STEP sample could not be made.");
        if (writer.Write(path.c_str()) != IFSelect_RetDone) Fail("The STEP sample could not be written.");
        return 0;
    }

    double Number(const std::string& text, double fallback)
    {
        char* end = nullptr;
        const double value = std::strtod(text.c_str(), &end);
        return end != text.c_str() && value > 0 ? value : fallback;
    }

    int Run(const std::vector<std::string>& args)
    {
        // Open CASCADE writes its messages to the console: not into the output BamCam reads.
        Message::DefaultMessenger()->RemovePrinters(STANDARD_TYPE(Message_PrinterOStream));
        static char buffer[1 << 16];
        std::setvbuf(stdout, buffer, _IOFBF, sizeof buffer);
        try
        {
            if (args.size() >= 2 && args[0] == "read")
                return ReadCommand(args[1], args.size() > 2 ? Number(args[2], 0.02) : 0.02, args.size() > 3 ? Number(args[3], 0.3) : 0.3);
            if (args.size() >= 2 && args[0] == "sample") return SampleCommand(args[1]);
            if (!args.empty() && args[0] == "version")
            {
                std::printf("bamcam-occt 1, Open CASCADE %s\n", OCC_VERSION_COMPLETE);
                return 0;
            }
            Fail("Use: bamcam-occt read <file> [linear deflection] [angular deflection] | sample <file> | version");
        }
        catch (const Standard_Failure& failure)
        {
            Fail(std::string("Open CASCADE: ") + (failure.GetMessageString() ? failure.GetMessageString() : "error"));
        }
        catch (const std::exception& failure)
        {
            Fail(failure.what());
        }
        return 2;
    }
}

#ifdef _WIN32
// The arguments as UTF-8 (Open CASCADE opens files by UTF-8 names), also for names with umlauts.
int wmain(int argc, wchar_t** argv)
{
    std::vector<std::string> args;
    for (int i = 1; i < argc; i++)
    {
        const int size = WideCharToMultiByte(CP_UTF8, 0, argv[i], -1, nullptr, 0, nullptr, nullptr);
        std::string text(size > 0 ? size - 1 : 0, '\0');
        if (size > 1) WideCharToMultiByte(CP_UTF8, 0, argv[i], -1, text.data(), size, nullptr, nullptr);
        args.push_back(text);
    }
    return Run(args);
}
#else
int main(int argc, char** argv)
{
    return Run(std::vector<std::string>(argv + 1, argv + argc));
}
#endif
