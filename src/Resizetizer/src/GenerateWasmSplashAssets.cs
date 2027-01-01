﻿using Microsoft.Build.Framework;
using Microsoft.Build.Utilities;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Uno.Resizetizer;
public class GenerateWasmSplashAssets_v0 : Task
{
	[Required]
	public string IntermediateOutputPath { get; set; }

	[Required]
	public string OutputFile { get; set; }

	[Required]
	public ITaskItem[] UnoSplashScreen { get; set; }

	[Required]
	public ITaskItem[] EmbeddedResources { get; set; }

	[Output]
	public ITaskItem UserAppManifest { get; set; }

	/// <summary>
	/// The splash screen SVGs the loader shows as they are, to deploy at the root of the app, as their Link says.
	/// </summary>
	[Output]
	public ITaskItem[] VectorImages { get; set; } = Array.Empty<ITaskItem>();


	public override bool Execute()
	{
#if DEBUG_RESIZETIZER

		//if (System.Diagnostics.Debugger.IsAttached)
		//{
		//	System.Diagnostics.Debugger.Break();
		//}
		//System.Diagnostics.Debugger.Launch();

#endif
		if (UnoSplashScreen is null || UnoSplashScreen.Length is 0 )
		{
			Log.LogWarning("Didn't find UnoSplashScreen.");
			return true;
		}

		var splash = UnoSplashScreen[0];

		var info = ResizeImageInfo.ParseSplashScreen(splash);

		UserAppManifest = EmbeddedResources.FirstOrDefault(x =>
		{
			var name = x.ToString();

			return name.EndsWith("AppManifest.js", StringComparison.OrdinalIgnoreCase)
			|| name.EndsWith("AppManifest", StringComparison.OrdinalIgnoreCase);
		});

		if (UserAppManifest is null)
		{
			Log.LogWarning("Didn't find AppManifest.js file.");
			return false;
		}

		var dir = Path.GetDirectoryName(OutputFile);
		Directory.CreateDirectory(dir);

		string? vectorImage = null;
		string? darkVectorImage = null;
		if (UsesVectorImages(splash))
		{
			var scale = SplashScale(splash, info.ForegroundScale);
			vectorImage = WriteVectorImage(info.Filename, info.OutputName, info, scale);
			darkVectorImage = info.DarkFile is { } darkFile
				? WriteVectorImage(darkFile, info.DarkFileOutputName!, info, scale)
				: null;

			VectorImages = new[] { vectorImage, darkVectorImage }
				.Where(name => name is not null)
				.Select(name => (ITaskItem)new TaskItem(Path.Combine(IntermediateOutputPath, name), new Dictionary<string, string> { ["Link"] = name! }))
				.ToArray();
		}

		FileHelper.WriteFileIfChanged(
			OutputFile,
			Log,
			writer => ProcessAppManifestFile(UserAppManifest.ToString(), info, vectorImage, darkVectorImage, writer));

		return true;
	}

	// On unless WasmVectorImage="false"
	static bool UsesVectorImages(ITaskItem splash) =>
		!bool.TryParse(splash.GetMetadata("WasmVectorImage"), out var enabled) || enabled;

	// The scale the PNG pipeline applies to a splash screen on WebAssembly, see ResizeImageInfo.Parse
	static double SplashScale(ITaskItem splash, double foregroundScale)
	{
		foreach (var name in new[] { "WasmScale", "Scale" })
		{
			if (double.TryParse(splash.GetMetadata(name), NumberStyles.Number, CultureInfo.InvariantCulture, out var scale))
			{
				return scale;
			}
		}

		return foregroundScale;
	}

	string? WriteVectorImage(string? source, string outputName, ResizeImageInfo info, double scale)
	{
		if (!ResizeImageInfo.IsVectorFilename(source))
		{
			return null;
		}

		var name = outputName + ".svg";
		var reason = SplashSvgWriter.Write(source!, info.BaseSize, scale, info.TintColor, Path.Combine(IntermediateOutputPath, name));
		if (reason is not null)
		{
			Log.LogMessage(MessageImportance.High, $"The splash screen '{source}' is shown from its PNG on WebAssembly: {reason}.");
			return null;
		}

		return name;
	}

	void ProcessAppManifestFile(in string appManifestPath, ResizeImageInfo info, string? vectorImage, string? darkVectorImage, StreamWriter writer)
	{
		using var reader = new StreamReader(File.OpenRead(appManifestPath));
		var fileToProcess = reader.ReadToEnd();

		var dic = FindWhatINeed(fileToProcess);

		dic["splashScreenImage"] = $"\"{info.OutputName}.scale-200.png\"";

		var background = SplashColorOrNull(info.Color);
		var darkBackground = SplashColorOrNull(info.DarkBackgroundColor);

		if (background is not null)
		{
			dic["splashScreenColor"] = background;
		}

		if (darkBackground is not null)
		{
			if (background is not null)
			{
				dic["lightThemeBackgroundColor"] = background;
			}

			dic["darkThemeBackgroundColor"] = darkBackground;
		}

		if (SplashColorOrNull(info.AccentColor) is { } accent)
		{
			dic["accentColor"] = accent;
		}

		if (SplashColorOrNull(info.DarkAccentColor) is { } darkAccent)
		{
			dic["darkThemeAccentColor"] = darkAccent;
		}

		if (info.DarkFileOutputName is { } darkName)
		{
			dic["splashScreenImageDark"] = $"\"{darkName}.scale-200.png\"";
		}

		// splashScreenImage stays the PNG: the Toolkit's ExtendedSplashScreen and older bootstrappers read it
		if (vectorImage is not null)
		{
			dic["splashScreenVectorImage"] = $"\"{vectorImage}\"";
		}

		if (darkVectorImage is not null)
		{
			dic["splashScreenVectorImageDark"] = $"\"{darkVectorImage}\"";
		}

		WriteToFile(dic, writer);
	}

	static void WriteToFile(Dictionary<string, string> dic, StreamWriter writer)
	{
		var sb = new StringBuilder(@"var UnoAppManifest = {").AppendLine();
		foreach (var kvp in dic)
		{
			var key = kvp.Key;
			var value = kvp.Value;
			sb.AppendLine($"    {key}: {value},");
		}
		sb.Append('}');

		var final = sb.ToString();

		writer.Write(final);
	}

	static Dictionary<string, string> FindWhatINeed(string fileToProcess)
	{
		var indexOfSymbol = fileToProcess.IndexOf('{');
		var indexOfSymbolClose = fileToProcess.IndexOf('}');
		var input = fileToProcess.Substring(++indexOfSymbol, indexOfSymbolClose - indexOfSymbol);

		var dictionary = (from pair in input.Split(',')
						  let component = pair.Split(':')
						  where component.Length == 2
						  select new { Key = component[0].Trim(), Value = component[1].Trim() })
					  .ToDictionary(x => x.Key, x => x.Value);

		return dictionary;
	}

	// Unset (missing or fully transparent) colors are omitted so the bootstrapper's theme defaults apply
	static string? SplashColorOrNull(SKColor? skColor)
	{
		if (skColor is not { Alpha: > 0 } color)
		{
			return null;
		}

		return $"\"{Utils.SkiaColorWithoutAlpha(color)}\"";
	}
}
