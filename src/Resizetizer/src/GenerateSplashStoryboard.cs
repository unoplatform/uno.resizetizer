using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using SkiaSharp;

namespace Uno.Resizetizer
{
	/// <summary>
	/// Generates the UnoSplash.storyboard file for iOS splash screens
	/// </summary>
	public class GenerateSplashStoryboard_v0 : Task, ILogger
	{
		const string CatalogName = "Assets.xcassets";
		const string ImageSetName = "UnoSplashImage";
		const string ColorSetName = "UnoSplashBackgroundColor";
		static readonly decimal[] Scales = { 1m, 2m, 3m };

		[Required]
		public string OutputFile { get; set; }

		[Required]
		public ITaskItem[] UnoSplashScreen { get; set; }

		/// <summary>
		/// The target platform identifier (e.g. ios, tvos), which decides the storyboard's target runtime.
		/// </summary>
		public string TargetPlatform { get; set; }

		/// <summary>
		/// The asset catalog files of a splash screen that follows the light and dark appearance, empty otherwise.
		/// Their Link is their path in the app's asset catalog.
		/// </summary>
		[Output]
		public ITaskItem[] SplashAssets { get; set; }

		public override bool Execute()
		{
#if DEBUG_RESIZETIZER
			//System.Diagnostics.Debugger.Launch();
#endif
			var splash = UnoSplashScreen[0];

			var info = ResizeImageInfo.ParseSplashScreen(splash);

			var outputFileName = info.OutputName;
			var image = outputFileName + ".png";
			string namedColor = null;

			var color = info.Color ?? SKColors.White;
			float r = color.Red / (float)byte.MaxValue;
			float g = color.Green / (float)byte.MaxValue;
			float b = color.Blue / (float)byte.MaxValue;
			float a = color.Alpha / (float)byte.MaxValue;

			var rStr = r.ToString(CultureInfo.InvariantCulture);
			var gStr = g.ToString(CultureInfo.InvariantCulture);
			var bStr = b.ToString(CultureInfo.InvariantCulture);
			var aStr = a.ToString(CultureInfo.InvariantCulture);

			var dir = Path.GetDirectoryName(OutputFile);
			Directory.CreateDirectory(dir);

			var catalog = Path.Combine(dir, CatalogName);
			var platformScale = IsTvOS(TargetPlatform) ? "TvOSScale" : "IOSScale";

			// Only an asset catalog has appearance variants, so a theme-aware splash references named assets
			var written = new List<string>();
			if (SplashScreenImage.Dark(splash, info, platformScale, this) is { } dark)
			{
				var light = SplashScreenImage.Light(splash, platformScale, this);

				written.Add(WriteColorSet(catalog, color, info.DarkBackgroundColor ?? color));
				written.AddRange(WriteImageSet(catalog, light, dark));

				image = ImageSetName;
				namedColor = ColorSetName;
			}

			SplashScreenImage.DeleteStaleFiles(catalog, written, Log);
			SplashAssets = written.Select(file => ToAssetItem(catalog, file)).ToArray();

			FileHelper.WriteFileIfChanged(
				OutputFile,
				Log,
				writer => SubstituteStoryboard(writer, image, rStr, gStr, bStr, aStr, TargetPlatform, namedColor));

			return !Log.HasLoggedErrors;
		}

		static bool IsTvOS(string targetPlatform) =>
			string.Equals(targetPlatform, "tvos", StringComparison.OrdinalIgnoreCase);

		static ITaskItem ToAssetItem(string catalog, string file)
		{
			var link = CatalogName + "/" + file.Substring(catalog.Length).TrimStart('\\', '/').Replace('\\', '/');

			return new TaskItem(file, new Dictionary<string, string>
			{
				["Link"] = link,
				["LogicalName"] = link,
				["TargetPath"] = link,
			});
		}

		static string WriteColorSet(string catalog, SKColor light, SKColor dark)
		{
			var file = Path.Combine(catalog, ColorSetName + ".colorset", "Contents.json");

			var contents = new JsonObject
			{
				["colors"] = new JsonArray(ColorEntry(light, isDark: false), ColorEntry(dark, isDark: true)),
				["info"] = AppleIconAssetsGenerator.XcodeInfo(),
			};

			WriteJson(file, contents);
			return file;
		}

		static JsonObject ColorEntry(SKColor color, bool isDark)
		{
			var entry = new JsonObject();
			if (isDark)
			{
				entry["appearances"] = DarkAppearance();
			}

			entry["color"] = new JsonObject
			{
				["color-space"] = "srgb",
				["components"] = new JsonObject
				{
					["alpha"] = (color.Alpha / (float)byte.MaxValue).ToString("0.000", CultureInfo.InvariantCulture),
					["blue"] = "0x" + color.Blue.ToString("X2", CultureInfo.InvariantCulture),
					["green"] = "0x" + color.Green.ToString("X2", CultureInfo.InvariantCulture),
					["red"] = "0x" + color.Red.ToString("X2", CultureInfo.InvariantCulture),
				},
			};
			entry["idiom"] = "universal";

			return entry;
		}

		static JsonArray DarkAppearance() =>
			new(new JsonObject
			{
				["appearance"] = "luminosity",
				["value"] = "dark",
			});

		static IEnumerable<string> WriteImageSet(string catalog, SplashScreenImage light, SplashScreenImage dark)
		{
			var directory = Path.Combine(catalog, ImageSetName + ".imageset");
			var images = new JsonArray();
			var files = new List<string>();

			foreach (var (image, suffix) in new[] { (light, ""), (dark, "-dark") })
			{
				foreach (var scale in image.GetScales(Scales))
				{
					var scaleName = scale.ToString("0", CultureInfo.InvariantCulture) + "x";
					var fileName = $"{ImageSetName}{suffix}@{scaleName}.png";

					image.Write(scale, Path.Combine(directory, fileName));
					files.Add(Path.Combine(directory, fileName));

					var entry = new JsonObject();
					if (image == dark)
					{
						entry["appearances"] = DarkAppearance();
					}

					entry["filename"] = fileName;
					entry["idiom"] = "universal";
					entry["scale"] = scaleName;
					images.Add(entry);
				}
			}

			var contents = Path.Combine(directory, "Contents.json");
			WriteJson(contents, new JsonObject
			{
				["images"] = images,
				["info"] = AppleIconAssetsGenerator.XcodeInfo(),
			});
			files.Add(contents);

			return files;
		}

		static void WriteJson(string file, JsonObject contents)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(file));
			FileHelper.WriteBytesIfChanged(file, Encoding.UTF8.GetBytes(contents.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
		}

		void ILogger.Log(string message)
		{
			Log?.LogMessage(message);
		}

		internal static void SubstituteStoryboard(TextWriter writer, string image, string r, string g, string b, string a, string targetPlatform = null, string namedColor = null)
		{
			var resourceName = IsTvOS(targetPlatform)
				? "UnoSplash.tvOS.storyboard"
				: "UnoSplash.storyboard";

			using var resourceStream = typeof(GenerateSplashStoryboard_v0).Assembly.GetManifestResourceStream(resourceName);
			using var reader = new StreamReader(resourceStream);

			string designColor = null;
			while (!reader.EndOfStream)
			{
				var line = reader.ReadLine()
					.Replace("{imageView.image}", image)
					.Replace("{color.red}", r)
					.Replace("{color.green}", g)
					.Replace("{color.blue}", b)
					.Replace("{color.alpha}", a);

				if (namedColor is not null)
				{
					var content = line.TrimStart();
					var indent = line.Substring(0, line.Length - content.Length);

					// The named color comes from the asset catalog, Interface Builder keeps the light one for design time
					if (content.StartsWith("<color key=\"backgroundColor\"", StringComparison.Ordinal))
					{
						designColor = content.Replace(" key=\"backgroundColor\"", "");
						line = $"{indent}<color key=\"backgroundColor\" name=\"{namedColor}\"/>";
					}
					else if (content.StartsWith("</resources>", StringComparison.Ordinal))
					{
						writer.WriteLine($"{indent}    <namedColor name=\"{namedColor}\">");
						writer.WriteLine($"{indent}        {designColor}");
						writer.WriteLine($"{indent}    </namedColor>");
					}
				}

				writer.WriteLine(line);
			}
		}
	}
}
