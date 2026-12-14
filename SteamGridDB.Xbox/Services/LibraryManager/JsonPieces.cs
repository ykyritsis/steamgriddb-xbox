using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SteamGridDB.Xbox.Services.LibraryManager
{
    /// <summary>Reads a large JSON file one object at a time, so it never has to be in memory as a whole.</summary>
    public static class JsonPieces
    {
        /// <summary>The text of each object in an array that is a property of the file's root object.</summary>
        public static IEnumerable<string> ReadObjects(TextReader reader, string property)
        {
            char[] block = new char[16384];
            StringBuilder text = new StringBuilder();
            string last = string.Empty;        // the string before this place: the name of the property being read
            int depth = 0;
            bool inString = false, escaped = false, inside = false;
            int read;

            while ((read = reader.Read(block, 0, block.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    char c = block[i];
                    bool keep = inside && depth > 2;

                    if (keep)
                    {
                        text.Append(c);
                    }

                    if (inString)
                    {
                        if (escaped)
                        {
                            escaped = false;
                        }
                        else if (c == '\\')
                        {
                            escaped = true;
                        }
                        else if (c == '"')
                        {
                            inString = false;

                            if (depth == 1)
                            {
                                last = text.ToString();
                                text.Clear();
                            }
                        }
                        else if (depth == 1)
                        {
                            text.Append(c);
                        }
                    }
                    else if (c == '"')
                    {
                        inString = true;
                    }
                    else if (c == '{' || c == '[')
                    {
                        depth++;

                        if (depth == 2 && c == '[' && last == property)
                        {
                            inside = true;
                        }
                        else if (depth == 3 && inside)
                        {
                            text.Append(c);
                        }
                    }
                    else if (c == '}' || c == ']')
                    {
                        depth--;

                        if (inside && depth == 2)
                        {
                            yield return text.ToString();
                            text.Clear();
                        }
                        else if (inside && depth == 1)
                        {
                            yield break;
                        }
                    }
                }
            }
        }
    }
}
