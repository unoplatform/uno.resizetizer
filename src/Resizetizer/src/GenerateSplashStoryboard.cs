using System.Globalization;
using System.IO;
using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using SkiaSharp;

namespace Uno.Resizetizer
{
	/// <summary>
	/// Generates the UnoSplash.storyboard file for iOS splash screens
	/// </summary>
	public class GenerateSplashStoryboard_v0 : Task
	{
		[Required]
		public string OutputFile { get; set; }

		[Required]
		public ITaskItem[] UnoSplashScreen { get; set; }

		/// <summary>
		/// The target platform identifier (e.g. ios, tvos), which decides the storyboard's target runtime.
		/// </summary>
		public string TargetPlatform { get; set; }

		// Bundled as @2x/@3x by Uno.Resizetizer.apple.targets, independently of the app's renderer
		internal const string LaunchImage = "uno_splash_launch.png";

		public override bool Execute()
		{
#if DEBUG_RESIZETIZER
			//System.Diagnostics.Debugger.Launch();
#endif
			var splash = UnoSplashScreen[0];

			var info = ResizeImageInfo.ParseSplashScreen(splash);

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

			FileHelper.WriteFileIfChanged(
				OutputFile,
				Log,
				writer => SubstituteStoryboard(writer, LaunchImage, rStr, gStr, bStr, aStr, TargetPlatform));

			return !Log.HasLoggedErrors;
		}

		internal static void SubstituteStoryboard(TextWriter writer, string image, string r, string g, string b, string a, string targetPlatform = null)
		{
			var resourceName = string.Equals(targetPlatform, "tvos", System.StringComparison.OrdinalIgnoreCase)
				? "UnoSplash.tvOS.storyboard"
				: "UnoSplash.storyboard";

			using var resourceStream = typeof(GenerateSplashStoryboard_v0).Assembly.GetManifestResourceStream(resourceName);
			using var reader = new StreamReader(resourceStream);

			while (!reader.EndOfStream)
			{
				var line = reader.ReadLine()
					.Replace("{imageView.image}", image)
					.Replace("{color.red}", r)
					.Replace("{color.green}", g)
					.Replace("{color.blue}", b)
					.Replace("{color.alpha}", a);

				writer.WriteLine(line);
			}
		}
	}
}
