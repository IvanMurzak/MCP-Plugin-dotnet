/*
┌────────────────────────────────────────────────────────────────────────┐
│  Author: Ivan Murzak (https://github.com/IvanMurzak)                   │
│  Repository: GitHub (https://github.com/IvanMurzak/MCP-Plugin-dotnet)  │
│  Copyright (c) 2025 Ivan Murzak                                        │
│  Licensed under the Apache License, Version 2.0.                       │
│  See the LICENSE file in the project root for more information.        │
└────────────────────────────────────────────────────────────────────────┘
*/

using System.IO;
using System.Linq;

namespace com.IvanMurzak.ReflectorNet.Utils
{
    public static class FileUtils
    {
        public static bool FileExistsWithoutExtension(string directoryPath, string fileNameWithoutExtension)
        {
            if (!Directory.Exists(directoryPath))
                return false;

            return Directory.GetFiles(directoryPath, $"{fileNameWithoutExtension}*").Any();
        }
        public static string? ReadFileContent(string filePath)
        {
            if (!File.Exists(filePath))
                return null;
            try
            {
                return File.ReadAllText(filePath);
            }
            catch
            {
                return null;
            }
        }
    }
}
