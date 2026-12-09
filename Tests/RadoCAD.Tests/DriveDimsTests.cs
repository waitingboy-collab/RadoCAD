using System.Windows.Media.Media3D;
using RadoCAD.Model;

namespace RadoCAD.Tests;

/// <summary>0.44: водещи размери — показване върху модела и смяна (двоен клик), и в сглобка.</summary>
[Collection("FeatureCache")]
public class DriveDimsTests
{
    static FeaturePart Box(double w = 100, double d = 60, double h = 40, string name = "Кутия")
    {
        var p = FeaturePart.FromSolid(new BoxSolid { Width = w, Depth = d, Height = h, Name = name });
        p.Name = name;
        return p;
    }

    static DriveDim Dim(Solid3D s, string prop) => DriveDims.Dims(s).First(d => d.Prop == prop);
    static Rect3D B(FeaturePart p) => PolyUtil.Bounds(p.Evaluate().Body);

    [Fact]
    public void Box_ShowsThreeDims_OnTheRightAxes()
    {
        var p = Box();
        var dims = DriveDims.Dims(p);
        Assert.Equal(3, dims.Count);
        var h = Dim(p, nameof(BoxSolid.Height));
        T.AssertEq(40, h.Value);
        Assert.Equal("40", h.Dim.Text);
        var v = h.Dim.Lines[0].B - h.Dim.Lines[0].A;
        T.AssertEq(40, Math.Abs(v.Z), 1e-9);                     // по Z
        Assert.Contains("Височина", h.Label);
        Assert.Null(DriveDims.NotEditable(p));
    }

    [Fact]
    public void Box_Height_40_To_60()
    {
        var p = Box();
        Assert.Null(DriveDims.Apply(p, Dim(p, nameof(BoxSolid.Height)), "60"));
        T.AssertEq(60, B(p).SizeZ, 1e-9);
        T.AssertEq(100, B(p).SizeX, 1e-9);
        T.AssertEq(60, Dim(p, nameof(BoxSolid.Height)).Value);
    }

    [Fact]
    public void Apply_BadInput_KeepsValue()
    {
        var p = Box();
        var h = Dim(p, nameof(BoxSolid.Height));
        Assert.NotNull(DriveDims.Apply(p, h, "abc"));
        Assert.NotNull(DriveDims.Apply(p, h, "-5"));
        Assert.NotNull(DriveDims.Apply(p, h, "0"));
        T.AssertEq(40, B(p).SizeZ, 1e-9);
        Assert.Null(DriveDims.Apply(p, h, "55,5"));               // запетая = десетична точка
        T.AssertEq(55.5, B(p).SizeZ, 1e-9);
    }

    [Fact]
    public void PlainSolid_Cylinder_DiameterAndHeight()
    {
        var c = new CylinderSolid { Radius = 10, Height = 30, X = 50 };
        var d = Dim(c, nameof(CylinderSolid.Radius));
        T.AssertEq(20, d.Value);
        Assert.StartsWith("Ø", d.Dim.Text);
        Assert.Null(DriveDims.Apply(c, d, "Ø30"));
        T.AssertEq(15, c.Radius);
        Assert.Null(DriveDims.Apply(c, Dim(c, nameof(CylinderSolid.Height)), "45"));
        T.AssertEq(45, c.Height);
        // в света размерите са преместени с тялото
        var w = DriveDims.For(c).First(x => x.Prop == nameof(CylinderSolid.Height));
        Assert.True(w.Dim.TextAt.X > 40);
    }

    [Fact]
    public void Hole_Diameter_NumberAndIsoSize()
    {
        var p = Box();
        var hole = new HoleFeature { Name = "Отвор 1", Size = MetricSize.M8, ThroughAll = true, Spots = { new HoleSpot { P = new Point3D(50, 30, 40), N = new Vector3D(0, 0, 1) } } };
        p.Features.Add(hole);
        p.Evaluate();
        Assert.Null(hole.Error);
        var d = DriveDims.Dims(p).Single(x => x.IsHole);
        T.AssertEq(9, d.Value);                                    // отвор за болт M8
        Assert.True(PolyUtil.Inside(p.Evaluate().Body, new Point3D(50 + 5.8, 30, 20)));

        Assert.Null(DriveDims.Apply(p, d, "12"));
        T.AssertEq(12, hole.Diameter);
        Assert.False(PolyUtil.Inside(p.Evaluate().Body, new Point3D(50 + 5.8, 30, 20)));

        Assert.Null(DriveDims.Apply(p, d, "M10"));
        Assert.Equal(MetricSize.M10, hole.Size);
        T.AssertEq(0, hole.Diameter);
        T.AssertEq(11, d.Value);

        Assert.Null(DriveDims.Apply(p, d, "11"));                 // стандартният — остава „по стандарта“
        T.AssertEq(0, hole.Diameter);
        Assert.NotNull(DriveDims.Apply(p, d, "M7"));
        Assert.Equal(MetricSize.M10, hole.Size);
    }

    [Fact]
    public void Hole_Depth_WhenBlind()
    {
        var p = Box();
        var hole = new HoleFeature { Name = "Отвор 1", Type = HoleType.Tapped, Size = MetricSize.M6, ThroughAll = false, Depth = 15, Spots = { new HoleSpot { P = new Point3D(50, 30, 40), N = new Vector3D(0, 0, 1) } } };
        p.Features.Add(hole);
        var dims = DriveDims.Dims(p);
        Assert.Equal("M6", dims.Single(x => x.IsHole).Dim.Text);
        Assert.Equal("M6", dims.Single(x => x.IsHole).EditText);
        var depth = dims.Single(x => x.Feature == hole && x.Prop == nameof(HoleFeature.Depth));
        Assert.Null(DriveDims.Apply(p, depth, "25"));
        T.AssertEq(25, hole.Depth);
        Assert.Null(hole.Error);
    }

    [Fact]
    public void Fillet_Radius_ErrorIsRolledBack()
    {
        var p = Box();
        var f = new FilletFeature { Name = "Закръгление 1", Radius = 3, Edges = { new EdgeRef { A = new Point3D(0, 0, 40), B = new Point3D(100, 0, 40) } } };
        p.Features.Add(f);
        p.Evaluate();
        Assert.Null(f.Error);
        var d = Dim(p, nameof(FilletFeature.Radius));
        Assert.Equal("R3", d.Dim.Text);
        Assert.Null(DriveDims.Apply(p, d, "5"));
        T.AssertEq(5, f.Radius);
        var err = DriveDims.Apply(p, d, "500");                    // по-голямо от тялото
        Assert.NotNull(err);
        T.AssertEq(5, f.Radius);                                   // старата стойност
        Assert.Null(f.Error);
    }

    [Fact]
    public void Template_Corpus_HeightEditable()
    {
        var t = new CorpusTemplate { Length = 120, Width = 80, Height = 40, Wall = 2, LidHeight = 12 };
        var (bp, _) = Corpus.Parts(t);
        var dims = DriveDims.Dims(bp);
        Assert.Contains(dims, d => d.Prop == nameof(CorpusTemplate.Length));
        Assert.Contains(dims, d => d.Prop == nameof(CorpusTemplate.Height));
        Assert.Contains(dims, d => d.Prop == nameof(CorpusTemplate.Wall));
    }

    [Fact]
    public void Mesh_NotEditable()
    {
        var m = Csg.UnionSolids(new List<Solid3D> { new BoxSolid() });
        Assert.NotNull(DriveDims.NotEditable(m));
        Assert.Empty(DriveDims.Dims(m));
    }

    /// <summary>Проверката от заданието: в сглобка капакът и съседните детайли се нагласят.</summary>
    [Fact]
    public void Assembly_BoxHeight_StackedBoxFollows_AllCopies()
    {
        var a = Box(100, 60, 40, "Основа");
        var b = Box(100, 60, 10, "Плоча");
        b.Z = 40;
        var doc = new CadDocument();
        doc.Solids.Add(a); doc.Solids.Add(b);
        var asm = new Assembly();
        var pa = Assembly.FromBodies(new List<Solid3D> { a }, a.Name);
        var pb = Assembly.FromBodies(new List<Solid3D> { b }, b.Name);
        var ca = asm.AddInstance(pa, Frame3D.Translation((Vector3D)pa.Origin));
        ca.Fixed = true;
        var ca2 = asm.AddInstance(pa, Frame3D.Translation(new Vector3D(200, 0, 0)));   // копие
        ca2.Fixed = true;
        var cb = asm.AddInstance(pb, Frame3D.Translation((Vector3D)pb.Origin));
        asm.Mates.Add(new Mate { Name = "горе", Type = MateType.Mate, CompA = ca.Id, RefA = new GeomRef { P = new Point3D(0, 0, 40), N = new Vector3D(0, 0, 1) },
                                  CompB = cb.Id, RefB = new GeomRef { P = new Point3D(0, 0, 0), N = new Vector3D(0, 0, -1) } });
        asm.Mates.Add(new Mate { Name = "отпред", Type = MateType.Flush, CompA = ca.Id, RefA = new GeomRef { P = new Point3D(0, -30, 20), N = new Vector3D(0, -1, 0) },
                                  CompB = cb.Id, RefB = new GeomRef { P = new Point3D(0, -30, 5), N = new Vector3D(0, -1, 0) } });
        MateSolver.Solve(asm);
        T.AssertEq(40, AssemblyOps.Bounds(asm, cb).Z, 1e-4);

        Assert.Null(DriveDims.Apply(a, Dim(a, nameof(BoxSolid.Height)), "60"));
        Assert.Equal(1, asm.SyncBodies(doc.Solids));
        MateSolver.Solve(asm);
        T.AssertEq(60, AssemblyOps.Bounds(asm, ca).SizeZ, 1e-6);
        T.AssertEq(60, AssemblyOps.Bounds(asm, ca2).SizeZ, 1e-6);  // и копието
        T.AssertEq(60, AssemblyOps.Bounds(asm, cb).Z, 1e-4);       // плочата е отгоре
        T.AssertEq(60, asm.Mates[0].RefA.P.Z, 1e-6);               // препратката е на новото горно лице
        Assert.Empty(AssemblyOps.Interferences(asm));
    }

    [Fact]
    public void Assembly_CorpusHeight_LidFollows()
    {
        var t = new CorpusTemplate
        {
            Length = 120, Width = 80, Height = 40, Wall = 2, LidHeight = 12, Joint = CorpusJoint.Lip, LipHeight = 3, Clearance = 0.2,
            Bosses = true, Screw = CorpusScrew.M3,
        };
        var (bp, lp) = Corpus.Parts(t);
        bp.Name = "База"; lp.Name = "Капак";
        var doc = new CadDocument();
        doc.Solids.Add(bp); doc.Solids.Add(lp);
        var asm = new Assembly();
        var (cb, cl) = Corpus.Assemble(asm, bp, lp);

        var h = Dim(bp, nameof(CorpusTemplate.Height));
        Assert.Null(DriveDims.Apply(bp, h, "60"));
        Templates.Sync(doc, t);                                    // както в програмата: капакът се мести с базата
        Assert.Equal(2, asm.SyncBodies(doc.Solids));
        MateSolver.Solve(asm);
        foreach (var m in asm.Mates)
        {
            var (lin, ang) = MateSolver.Residual(asm, m);
            Assert.True(lin < 1e-3 && ang < 1e-3, $"{m.Name}: {lin} / {ang}");
        }
        var bb = AssemblyOps.Bounds(asm, cb);
        var lb = AssemblyOps.Bounds(asm, cl);
        T.AssertEq(bb.Z + t.BaseHeight, lb.Z, 1e-4);
        T.AssertEq(bb.Z + 60, lb.Z + lb.SizeZ, 1e-4);
        Assert.Empty(AssemblyOps.Interferences(asm));
    }
}
