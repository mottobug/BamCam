//====================================
//
//===================================
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Platform;
using Avalonia.Controls.Shapes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BamCam.Core.Geometry;   // Point2, Point3
using BamCam.Core.Model;      // SurfaceEntity
using BamCam.Plugins;         // IBamCamPlugin, IPluginHost, PluginCommand
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Design;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection.Metadata;
using System.Threading.Tasks;
using System.Transactions;


namespace DSMExport
{

    public sealed class DSMExportPlugin : IBamCamPlugin
    {
        public void Initialize(IPluginHost host)
        {
            var german = host.Language == "de";
            host.AddCommand(new PluginCommand
            {
                Header = german ? "_DSMExport..." : "_DSMExport...",
                Menu = "Plugins",                  // "Plugins", "Draw", "Edit" or "Machining"
                Description = german ? "Exportiert ausgewählte Zeilen in die DSM-Importdatei (.txt)." : "Exports selected lines to DSM import file (.txt)",
                RequiresSelection = true,
                Execute = async ctx => await DSMExportCommand.Run(ctx, german),

            });
        }




    }

    public enum OutputType { StraightLine, Spline }
    // public enum DimensionType { TwoD, ThreeD}

    internal static class DSMExportCommand
    {

        private static readonly DSMExportValues Last = new();    // keeps the values for the session
        public static async Task<Task> Run(ICommandContext ctx, bool german)
        {
            var entities = ctx.Selection;
            bool validfound = false;
            if (entities == null)
            {
                ctx.Log(german ? "Mindestens eine Entität muss ausgewählt werden." : "At least one entity must be selected.");
                return Task.CompletedTask;
            }

            //var param1 = await ctx.AskNumber("DSMExport", "Param 1", 3);
            //var param2 = await ctx.AskText("DSMExport", "Param 2", "AAA");
            bool done = await ctx.AskValues("DSMExport", Last);



            int numEntities = 0;
            foreach (Entity entity in entities)
            {
                numEntities++;
            }
            ctx.Log($"DSMExport: Number of entities: {numEntities}");
            ctx.Log($"LineType={Last.lineType}   Fit={Last.fit}  Tolerance={Last.tolerance}");

            string outputText = "";

            string data = GetData(ctx, Last, entities, out validfound);
            outputText += headerText(Last);
            outputText += data;
            if (validfound)
            {
                saveData(ctx, outputText, german);
            }

            return Task.CompletedTask;
        }

        public static String headerText(DSMExportValues Last)
        {
            String header = "";
            header += "3d=false" + Environment.NewLine;
            if (Last.lineType == OutputType.StraightLine)
            {
                header += "Polyline=true" + Environment.NewLine;

            }
            else
            {
                header += "Polyline=false" + Environment.NewLine;
                if (Last.fit) header += "fit=true" + Environment.NewLine + "fittol=" + Last.tolerance.ToString() + Environment.NewLine;
                else header += "fit=false" + Environment.NewLine;
            }

            return header;
        }

        //============================================
        //  Get data for each entity selected
        //============================================
        public static string GetData(ICommandContext ctx, DSMExportValues Last, IReadOnlyList<Entity> entities, out bool validfound)
        {
            String data = "";
            double Xp = 0.0;
            double Yp = 0.0;

            double Xp0 = 0.0;
            double Yp0 = 0.0;
            validfound = false;

            foreach (Entity entity in entities)
            {
                if (entity is PointListEntity)
                {
                    PointListEntity points = (PointListEntity)entity;
                    if (points == null) continue;
                    validfound = true;
                    foreach (Point3 point in points.Points)
                    {
                        Xp = point.X;
                        Yp = point.Y;
                        data += dataLine(Xp, Yp, 0);
                        data += Environment.NewLine;
                    }
                }
                else if (entity is LineEntity)
                {
                    LineEntity line = (LineEntity)entity;
                    validfound = true;
                    var paths = line.ToPaths();
                    foreach (Path2 path in paths)
                    {
                        var vertices = path.Vertices.ToList();
                        var startPoint = path.StartPoint;
                        var endPoint = path.EndPoint;
                        Xp = startPoint.X;
                        Yp = startPoint.Y;
                        data += dataLine(Xp, Yp, 0.0);
                        Xp = endPoint.X;
                        Yp = endPoint.Y;
                        data += dataLine(Xp, Yp, 0.0);

                    }
                    data += Environment.NewLine;
                }
                if (entity is RectEntity)
                {
                    RectEntity rect = (RectEntity)entity;
                    validfound = true;
                    double width = rect.Width;
                    double height = rect.Height;
                    Xp = rect.LowerLeft.X;
                    Yp = rect.LowerLeft.Y;
                    if (Last.lineType == OutputType.StraightLine)
                    {
                        data += dataLine(Xp, Yp, 0);
                        data += dataLine(Xp, Yp + height, 0);
                        data += dataLine(Xp + width, Yp + height, 0);
                        data += dataLine(Xp + width, Yp, 0);
                        data += dataLine(Xp, Yp, 0);
                    }
                    else
                    {
                        data += dataLine(Xp, Yp, 0);
                        data += dataLine(Xp, Yp + height, 0);
                        data += Environment.NewLine;
                        data += dataLine(Xp, Yp + height, 0);
                        data += dataLine(Xp + width, Yp + height, 0);
                        data += Environment.NewLine;
                        data += dataLine(Xp + width, Yp + height, 0);
                        data += dataLine(Xp + width, Yp, 0);
                        data += Environment.NewLine;
                        data += dataLine(Xp + width, Yp, 0);
                        data += dataLine(Xp, Yp, 0);
                    }
                    data += Environment.NewLine;
                }
                else if (entity is PolylineEntity)
                {
                    PolylineEntity p = (PolylineEntity)entity;
                    validfound = true;
                    var paths = p.ToPaths();
                    foreach (Path2 path in paths)
                    {
                        var vertices = path.Vertices.ToList();
                        var points = new List<(double X, double Y)>();
                        int segCount = path.Closed ? vertices.Count : vertices.Count - 1;
                        var tpoints = new List<Point2>();
                        
                        int j = 0;
                        if (Last.lineType == OutputType.StraightLine)
                        {
                            tpoints = path.Flatten(Last.tolerance);
                            foreach (Point2 point in tpoints)
                            {
                                if (j == 0)
                                {
                                    Xp0 = point.X;
                                    Yp0 = point.Y;
                                }
                                Xp = point.X;
                                Yp = point.Y;

                                data += dataLine(Xp, Yp, 0.0);

                                j++;
                            }



                            if (p.Closed)
                            {
                                data += dataLine(Xp0, Yp0, 0);
                            }
                            data += Environment.NewLine;
                        }
                        else    // spline output
                        {
                            tpoints = path.Flatten(Last.tolerance);
                            int n = tpoints.Count;
                            for (int i = 0; i < n - 1; i++)
                            {
                                Xp0 = tpoints[i].X;
                                Yp0 = tpoints[i].Y;
                                data += dataLine(Xp0, Yp0, 0);
                                Xp = tpoints[i + 1].X;
                                Yp = tpoints[i + 1].Y;
                                data += dataLine(Xp, Yp, 0);
                                data += Environment.NewLine;
                            }
                            if (p.Closed)
                            {
                                Xp0 = tpoints[n - 1].X;
                                Yp0 = tpoints[n - 1].Y;
                                data += dataLine(Xp0, Yp0, 0);
                                Xp = tpoints[0].X;
                                Yp = tpoints[0].Y;
                                data += dataLine(Xp, Yp, 0);
                                data += Environment.NewLine;
                            }

                        }
                    }

                }
                else if (entity is ArcEntity)
                {
                    ArcEntity arc = (ArcEntity)entity; //          ((ArcEntity)entity).                    ToPolyline();
                    var path = arc.ToPaths().FirstOrDefault();
                    if (path == null) continue;
                    validfound = true;
                    var points = new List<Point2>();

                    if (Last.lineType == OutputType.StraightLine)
                    {
                        points = path.Flatten(Last.tolerance);
                    }
                    else
                    {
                        points = path.Flatten(10.0 * Last.tolerance);
                    }


                    foreach (Point2 p in points)
                    {
                        Xp = p.X;
                        Yp = p.Y;

                        data += dataLine(Xp, Yp, 0);
                    }
                    data += Environment.NewLine;
                }
                else if (entity is CircleEntity)
                {
                    CircleEntity circle = (CircleEntity)entity;
                    var path = circle.ToPaths().FirstOrDefault();
                    if (path == null) continue;
                    validfound = true;
                    var points = new List<Point2>();


                    if (Last.lineType == OutputType.StraightLine)
                    {
                        points = path.Flatten(Last.tolerance);
                    }
                    else
                    {
                        points = path.Flatten(10.0 * Last.tolerance);
                    }
                    int j = 0;
                    foreach (Point2 p in points)
                    {
                        if (j == 0)
                        {
                            Xp0 = p.X;
                            Yp0 = p.Y;
                        }
                        Xp = p.X;
                        Yp = p.Y;

                        data += dataLine(Xp, Yp, 0);
                        j++;
                    }

                    data += dataLine(Xp0, Yp0, 0);  // always add closing line segment
                    data += Environment.NewLine;
                }
                else if (entity is SplineEntity)
                {
                    SplineEntity spline = (SplineEntity)entity;
                    validfound = true;
                    if (Last.lineType == OutputType.StraightLine)  // convert to Polyline
                    {

                        var path = spline.ToPaths().FirstOrDefault();
                        if (path == null) continue;
                        var points = new List<Point2>();
                        points = path.Flatten(Last.tolerance);

                        int j = 0;
                        foreach (Point2 p in points)
                        {
                            if (j == 0)
                            {
                                Xp0 = p.X;
                                Yp0 = p.Y;
                            }

                            Xp = p.X;
                            Yp = p.Y;
                            j++;
                            data += dataLine(Xp, Yp, 0);
                        }
                        if (spline.Closed) data += dataLine(Xp0, Yp0, 0);
                        data += Environment.NewLine;

                    }
                    else   // export control points for Spline
                    {
                        var cpoints = spline.ControlPoints.ToArray();
                        if (cpoints == null) continue;

                        for (int j = 0; j < cpoints.Count(); j += 3)   // skip Cambam intermediate points
                        {
                            if (j == 0)
                            {
                                Xp0 = cpoints[j].X;
                                Yp0 = cpoints[j].Y;

                            }
                            Xp = cpoints[j].X;
                            Yp = cpoints[j].Y;

                            data += dataLine(Xp, Yp, 0);

                        }
                        if (spline.Closed) data += dataLine(Xp0, Yp0, 0);
                        data += Environment.NewLine;
                    }
                }
            }
            if (!validfound) ctx.Log("No valid entities selected");
            return data;
        }
        public static String dataLine(double Xp, double Yp, double Zp)
        {
            String line = "";
            String doubleFormat = "{0:0.0000}";
            line += "0" + " " + String.Format(doubleFormat, Xp) + " " + String.Format(doubleFormat, Yp) + Environment.NewLine;



            return line;
        }
        public static async void saveData(ICommandContext ctx, string data, bool german)
        {
            var outputPath = await PickFile(false);
            if (outputPath == null) return;
            if (outputPath.Length == 0) return; // dialog cancelled
            try
            {
                File.WriteAllText(outputPath, data);
                ctx.Log(german ? $"Datei gespeichert als {outputPath}" : $"File saved as {outputPath}");

            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ctx.Log($"DSMExport: {ex.Message}");
                return;
            }

        }

        /// <summary>
        /// Shows an open file dialog on BamCam's main window. Returns the chosen path, "" when the user cancelled and
        /// null when there is no window to show it on. BamCam's Avalonia assemblies are shared with plugins.
        /// </summary>
        private static async Task<string?> PickFile(bool german)
        {
            return await Dispatcher.UIThread.InvokeAsync<string?>(async () =>
            {
                if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
                    return null;

                var files = await window.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = german ? "G-Code-Datei wählen (.txt)" : "File to save for DSM(.txt)",
                    DefaultExtension = "txt"

                });
                //return files.Count == 0 ? "" : files[0].TryGetLocalPath() ?? "";
                if (files == null) return null;
                return files.TryGetLocalPath();
            });
        }

    }

    //====================================================
    //  Data entry popup
    //====================================================
    public sealed class DSMExportValues()
    {
        [Category("Output Type"), DisplayName("Line Type"), Description("Output straight lines or splines")]
        public OutputType lineType { get; set; }

        [Category("Output Type"), DisplayName("Fit"), Description("Fits lines to points (DSM feature)")]
        public bool fit { get; set; } = false;

        [Category("Output Type"), DisplayName("Tolerance"), Description("Chord fit tolerance when flattening Arcs")]
        public double tolerance { get; set; } = 0.1;
        //[Category("Output Type"), DisplayName("Dimension"), Description("Dimnensions: 2D or 3D")]
        // public DimensionType threeD { get; set; }

       
    }
}
