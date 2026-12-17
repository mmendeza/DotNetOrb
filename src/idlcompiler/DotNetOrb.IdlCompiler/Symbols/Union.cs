// Copyright (c) DotNetOrb Team (dotnetorb@gmail.com). All rights reserved.
// Licensed under the MIT license. See LICENSE file in the project root for full license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DotNetOrb.IdlCompiler.Symbols
{
    public class Union: IDLSymbol, IScopeSymbol, ITypeSymbol, IFwdDeclSymbol
    { 
        public Scope NamingScope { get; set; }
        public bool IsForwardDeclaration { get; set; }
        public ITypeSymbol Discriminator { get; set; }        

        public int TCKind
        {
            get
            {
                return 16;
            }
        }

        public string IDLType
        {
            get
            {
                return "union";
            }
        }

        public string MappedType
        {
            get
            {
                if (String.IsNullOrEmpty(Namespace))
                {
                    return MappedName;
                }
                return Namespace + "." + MappedName;
            }
        }

        public string HelperName
        {
            get
            {
                return GetMappedName("", "Helper");
            }
        }

        public string FullHelperName
        {
            get
            {
                if (string.IsNullOrEmpty(Namespace))
                {
                    return GetMappedName("", "Helper");
                }
                return Namespace + "." + GetMappedName("", "Helper");
            }
        }

        public string TypeCodeExp
        {
            get
            {
                return $"{FullHelperName}.Type()";
            }
        }
        
        public Union(string name, List<Annotation> annotations = null) : base(name, annotations)
        {
        }


        public void Define(IFwdDeclSymbol symbol)
        {
            if (symbol is Union u)
            {
                IsForwardDeclaration = false;
                Discriminator = u.Discriminator;
                Annotations = u.Annotations;
            }
            else
            {
                throw new ArgumentException("Symbol must be an union definition");
            }
        }

        public void PrintRead(string indent, TextWriter sw, string streamName, string varName, int iteration)
        {
            sw.WriteLine($"{indent}{varName} = {FullHelperName}.Read({streamName});");
        }

        public void PrintWrite(string indent, TextWriter sw, string streamName, string varName, int iteration)
        {
            sw.WriteLine($"{indent}{FullHelperName}.Write({streamName}, {varName});");
        }

        public void PrintExtract(string indent, TextWriter sw, string anyName, string varName, string type = null)
        {
            sw.WriteLine($"{indent}{varName} = {FullHelperName}.Extract({anyName});");
        }

        public void PrintInsert(string indent, TextWriter sw, string anyName, string varName)
        {
            sw.WriteLine($"{indent}{FullHelperName}.Insert({anyName}, {varName});");
        }

        private IEnumerable<CaseStatement> Cases => NamingScope.Symbols.Values.OfType<CaseStatement>();
        private bool HasExplicitDefault => Cases.Any(c => c.IsDefault);

        private bool NeedsDiscriminatorConstructor => Cases.Any(c => c.IsDefault || c.CaseLabels.Count > 1);

        private static string LabelValue(object label) => label switch
        {
            Enumerator e => e.MappedType,
            BooleanLiteral b => (bool)b.GetValue() ? "true" : "false",
            _ => label.ToString()
        };

        // Choose a valid discriminator when assigning a default member from another branch.
        private string DefaultLabel()
        {
            var labels = Cases.SelectMany(c => c.CaseLabels).ToList();
            var type = Discriminator is TypeDefinition alias ? alias.ResolveDataType() : Discriminator;
            if (type is Enumeration enumeration)
            {
                return enumeration.Enumerators.First(e => !labels.Contains(e)).MappedType;
            }
            if (type.MappedType == "bool")
            {
                return labels.Any(l => LabelValue(l) == "false") ? "true" : "false";
            }
            var used = labels.Cast<Literal>().Select(l => l.GetValue() is char ch
                ? (decimal)ch : Convert.ToDecimal(l.GetValue())).ToHashSet();
            int candidate = 0;
            while (used.Contains(candidate))
            {
                candidate++;
            }
            if ((type.MappedType == "short" && candidate > short.MaxValue) ||
                (type.MappedType == "sbyte" && candidate > sbyte.MaxValue))
            {
                candidate = -1;
                while (used.Contains(candidate)) candidate--;
            }
            return $"({type.MappedType})({candidate})";
        }

        private static void PrintLabels(string indent, TextWriter sw, CaseStatement c)
        {
            foreach (var label in c.CaseLabels)
            {
                var value = LabelValue(label);
                sw.WriteLine($"{indent}case {value}:");
            }
        }

        private void PrintSetDefault(string indent, TextWriter sw)
        {
            sw.WriteLine($"{indent}public void SetDefault({Discriminator.MappedType} discriminator)");
            sw.WriteLine($"{indent}{{");
            var type = Discriminator is TypeDefinition alias ? alias.ResolveDataType() : Discriminator;
            if (type is Enumeration)
            {
                sw.WriteLine($"{indent}\tif (!System.Enum.IsDefined(typeof({type.MappedType}), discriminator))");
                sw.WriteLine($"{indent}\t\tthrow new CORBA.BadParam();");
            }
            sw.WriteLine($"{indent}\tswitch (discriminator)");
            sw.WriteLine($"{indent}\t{{");
            foreach (var c in Cases)
            {
                PrintLabels(indent + "\t\t", sw, c);
            }
            sw.WriteLine($"{indent}\t\t\tthrow new CORBA.BadParam();");
            sw.WriteLine($"{indent}\t\tdefault:");
            sw.WriteLine($"{indent}\t\t\t_Discriminator = discriminator;");
            sw.WriteLine($"{indent}\t\t\tbreak;");
            sw.WriteLine($"{indent}\t}}");
            sw.WriteLine($"{indent}}}");
            sw.WriteLine();
        }

        private void PrintReadCaseStatements(string indent, TextWriter sw, string streamName, string varName)
        {            
            foreach (IDLSymbol child in NamingScope.Symbols.Values)
            {
                if (child is CaseStatement c)
                {
                    PrintLabels(indent, sw, c);
                    if (c.IsDefault)
                    {
                        sw.WriteLine($"{indent}default:");
                    }
                    sw.WriteLine($"{indent}{{");
                    c.DataType.PrintRead($"{indent}\t", sw, streamName, $"{varName}.{c.MappedName}", 0);
                    sw.WriteLine($"{indent}\tbreak;");
                    sw.WriteLine($"{indent}}}");
                }               
            }
        }

        private void PrintWriteCaseStatements(string indent, TextWriter sw, string streamName, string varName)
        {
            foreach (IDLSymbol child in NamingScope.Symbols.Values)
            {
                if (child is CaseStatement c)
                {
                    PrintLabels(indent, sw, c);
                    if (c.IsDefault)
                    {
                        sw.WriteLine($"{indent}default:");
                    }
                    sw.WriteLine($"{indent}{{");
                    c.DataType.PrintWrite($"{indent}\t", sw, streamName, $"{varName}.{c.MappedName}", 0);
                    sw.WriteLine($"{indent}\tbreak;");
                    sw.WriteLine($"{indent}}}");
                }
            }
        }

        private void PrintTypeCodeExp(string indent, StreamWriter stream)
        {            
            stream.WriteLine($"{indent}var members = new List<CORBA.UnionMember>();");
            stream.WriteLine($"{indent}CORBA.Any anyLabel;");
            foreach (IDLSymbol child in NamingScope.Symbols.Values)
            {
                if (child is CaseStatement c)
                {                    
                    foreach (var lbl in c.CaseLabels)
                    {
                        stream.WriteLine($"{indent}anyLabel = CORBA.ORB.Init().CreateAny();");
                        if (lbl is Literal literal)
                        {
                            Discriminator.PrintInsert($"{indent}", stream, "anyLabel", LabelValue(literal));
                        }
                        else if (lbl is Enumerator enumerator)
                        {
                            Discriminator.PrintInsert($"{indent}", stream, "anyLabel", enumerator.MappedType);
                        }
                        
                        stream.WriteLine($"{indent}members.Add(new CORBA.UnionMember(\"{c.Name}\", anyLabel, {c.DataType.TypeCodeExp}, null));");
                    }
                    if (c.IsDefault)
                    {
                        stream.WriteLine($"{indent}anyLabel = CORBA.ORB.Init().CreateAny();");
                        stream.WriteLine($"{indent}anyLabel.InsertOctet(0);");
                        stream.WriteLine($"{indent}members.Add(new CORBA.UnionMember(\"{c.Name}\", anyLabel, {c.DataType.TypeCodeExp}, null));");
                    }
                }
            }
            stream.WriteLine($"{indent}type = CORBA.ORB.Init().CreateUnionTc({FullHelperName}.Id(), \"{(Compiler.TypeCodeFullNamespace ? FullName : Name)}\", {Discriminator.TypeCodeExp}, members.ToArray());");
        }

        private void GenerateHelper(DirectoryInfo currentDir)
        {
            var className = HelperName;
            var file = new FileInfo($"{currentDir.FullName}\\{className}.cs");
            using (StreamWriter stream = file.CreateText())
            {
                PrintComment(stream);
                PrintUsings(stream);
                stream.WriteLine();
                var indent = "";
                if (!String.IsNullOrEmpty(Namespace))
                {
                    indent = "\t";
                    stream.WriteLine($"namespace {Namespace}");
                    stream.WriteLine("{");
                }
                PrintHelper(currentDir, indent, stream);
                if (!String.IsNullOrEmpty(Namespace))
                {
                    stream.WriteLine($"}}");
                }
            }
        }

        private void PrintHelper(DirectoryInfo currentDir, string indent, StreamWriter stream)
        {
            var className = HelperName;
            stream.WriteLine($"{indent}public static class {className}");
            stream.WriteLine($"{indent}{{");
            stream.WriteLine($"{indent}\tprivate static volatile CORBA.TypeCode type;");
            stream.WriteLine();
            stream.WriteLine($"{indent}\tpublic static CORBA.TypeCode Type()");
            stream.WriteLine($"{indent}\t{{");
            stream.WriteLine($"{indent}\t\tif (type == null)");
            stream.WriteLine($"{indent}\t\t{{");
            stream.WriteLine($"{indent}\t\t\tlock (typeof({className}))");
            stream.WriteLine($"{indent}\t\t\t{{");
            stream.WriteLine($"{indent}\t\t\t\tif (type == null)");
            stream.WriteLine($"{indent}\t\t\t\t{{");
            PrintTypeCodeExp($"{indent}\t\t\t\t\t", stream);
            stream.WriteLine($"{indent}\t\t\t\t}}");
            stream.WriteLine($"{indent}\t\t\t}}");
            stream.WriteLine($"{indent}\t\t}}");
            stream.WriteLine($"{indent}\t\treturn type;");
            stream.WriteLine($"{indent}\t}}");
            stream.WriteLine();
            stream.WriteLine($"{indent}\tpublic static void Insert(CORBA.Any any, {MappedType} value)");
            stream.WriteLine($"{indent}\t{{");
            stream.WriteLine($"{indent}\t\tany.Type = Type();");
            stream.WriteLine($"{indent}\t\tWrite(any.CreateOutputStream(), value);");
            stream.WriteLine($"{indent}\t}}");
            stream.WriteLine();
            stream.WriteLine($"{indent}\tpublic static {MappedType} Extract(CORBA.Any any)");
            stream.WriteLine($"{indent}\t{{");
            stream.WriteLine($"{indent}\t\tvar inputStream = any.CreateInputStream();");
            stream.WriteLine($"{indent}\t\ttry");
            stream.WriteLine($"{indent}\t\t{{");
            stream.WriteLine($"{indent}\t\t\treturn Read(inputStream);");
            stream.WriteLine($"{indent}\t\t}}");
            stream.WriteLine($"{indent}\t\tfinally");
            stream.WriteLine($"{indent}\t\t{{");
            stream.WriteLine($"{indent}\t\t\tinputStream.Close();");
            stream.WriteLine($"{indent}\t\t}}");
            stream.WriteLine($"{indent}\t}}");
            stream.WriteLine();
            stream.WriteLine($"{indent}\tpublic static string Id()");
            stream.WriteLine($"{indent}\t{{");
            stream.WriteLine($"{indent}\t    return \"{RepositoryId}\";");
            stream.WriteLine($"{indent}\t}}");
            stream.WriteLine();
            stream.WriteLine($"{indent}\tpublic static {MappedType} Read(CORBA.IInputStream inputStream)");
            stream.WriteLine($"{indent}\t{{");
            stream.WriteLine($"{indent}\t\t{Discriminator.MappedType} disc;");
            Discriminator.PrintRead($"{indent}\t\t", stream, "inputStream", "disc", 0);
            var argument = NeedsDiscriminatorConstructor ? "disc" : "";
            stream.WriteLine($"{indent}\t\tvar result = new {MappedType}({argument});");
            stream.WriteLine($"{indent}\t\tswitch (disc)");
            stream.WriteLine($"{indent}\t\t{{");
            PrintReadCaseStatements($"{indent}\t\t\t", stream, "inputStream", "result");
            if (!HasExplicitDefault)
            {
                stream.WriteLine($"{indent}\t\t\tdefault:");
                stream.WriteLine($"{indent}\t\t\t\tresult.SetDefault(disc);");
                stream.WriteLine($"{indent}\t\t\t\tbreak;");
            }
            stream.WriteLine($"{indent}\t\t}}");
            stream.WriteLine($"{indent}\t\treturn result;");
            stream.WriteLine($"{indent}\t}}");
            stream.WriteLine();
            stream.WriteLine($"{indent}\tpublic static void Write(CORBA.IOutputStream outputStream, {MappedType} value)");
            stream.WriteLine($"{indent}\t{{");
            Discriminator.PrintWrite($"{indent}\t\t", stream, "outputStream", "value._Discriminator", 0);
            stream.WriteLine($"{indent}\t\tswitch (value._Discriminator)");
            stream.WriteLine($"{indent}\t\t{{");
            PrintWriteCaseStatements($"{indent}\t\t\t", stream, "outputStream", "value");
            stream.WriteLine($"{indent}\t\t}}");
            stream.WriteLine($"{indent}\t}}");
            stream.WriteLine();
            stream.WriteLine($"{indent}}}");
        }

        public override void Include(DirectoryInfo currentDir, string indent = "", StreamWriter stream = null)
        {
            if (IsIncluded)
            {
                return;
            }
            if (IsForwardDeclaration)
            {
                //throw new IdlCompilerException("undefined interface " + Name);
                Console.WriteLine("Undefined symbol " + Name);
            }
            else
            {
                IsIncluded = true;
                //if (ParentScope != null && ParentScope.Symbol != null)
                //{
                //    var dir = new DirectoryInfo($"{currentDir.FullName}\\{ParentScope.Symbol.GetMappedName()}");
                //    if (!dir.Exists)
                //    {
                //        dir.Create();
                //    }
                //    currentDir = dir;
                //}
                if (stream == null)
                {
                    var file = new FileInfo($"{currentDir.FullName}\\{MappedName}.cs");
                    using (stream = file.CreateText())
                    {
                        PrintComment(stream);
                        PrintUsings(stream);
                        if (!String.IsNullOrEmpty(Namespace))
                        {
                            stream.WriteLine($"namespace {Namespace}");
                            stream.WriteLine("{");
                        }
                        PrintClass(currentDir, $"{indent}\t", stream);
                        if (!String.IsNullOrEmpty(Namespace))
                        {
                            stream.WriteLine("}");
                        }
                    }
                    GenerateHelper(currentDir);
                }
                else
                {
                    PrintClass(currentDir, indent, stream);
                    PrintHelper(currentDir, indent, stream);
                }
            }
        }

        private void PrintClass(DirectoryInfo currentDir, string indent, StreamWriter stream)
        {
            stream.WriteLine($"{indent}[IdlName(\"{Name}\")]");
            stream.WriteLine($"{indent}[RepositoryID(\"{RepositoryId}\")]");
            stream.WriteLine($"{indent}[Helper(typeof({HelperName}))]");
            stream.WriteLine($"{indent}public partial class {MappedName}: CORBA.IIDLEntity, IEquatable<{MappedName}>");
            stream.WriteLine($"{indent}{{");
            //Process non members
            foreach (IDLSymbol symbol in NamingScope.Symbols.Values)
            {
                symbol.Include(currentDir, indent, stream);
            }
            //Default Constructor            
            stream.WriteLine($"{indent}\tpublic {MappedName}()");
            stream.WriteLine($"{indent}\t{{");
            stream.WriteLine($"{indent}\t}}");
            stream.WriteLine();
            if (NeedsDiscriminatorConstructor)
            {
                stream.WriteLine($"{indent}\tinternal {MappedName}({Discriminator.MappedType} discriminator)");
                stream.WriteLine($"{indent}\t{{");
                stream.WriteLine($"{indent}\t\t_Discriminator = discriminator;");
                stream.WriteLine($"{indent}\t}}");
                stream.WriteLine();
            }
            //Copy Constructor
            stream.WriteLine($"{indent}\tpublic {MappedName}({MappedName} other)");            
            stream.WriteLine($"{indent}\t{{");
            stream.WriteLine($"{indent}\t\t_Discriminator = other._Discriminator;");
            foreach (IDLSymbol symbol in NamingScope.Symbols.Values)
            {
                if (symbol is CaseStatement cs)
                {
                    var field = "_" + Utils.ToCamelCase(cs.MappedName);
                    stream.WriteLine($"{indent}\t\t{field} = other.{field};");
                }
            }
            stream.WriteLine($"{indent}\t}}");
            stream.WriteLine();
            //Equals
            stream.WriteLine($"{indent}\tpublic bool Equals({MappedName}? other)");
            stream.WriteLine($"{indent}\t{{");
            stream.WriteLine($"{indent}\t\tif (other == null) return false;");
            stream.WriteLine($"{indent}\t\tif (_Discriminator != other._Discriminator) return false;");
            stream.WriteLine($"{indent}\t\tswitch (_Discriminator)");
            stream.WriteLine($"{indent}\t\t{{");
            foreach (IDLSymbol symbol in NamingScope.Symbols.Values)
            {                
                if (symbol is CaseStatement cs)
                {
                    PrintLabels(indent + "\t\t\t", stream, cs);
                    if (cs.IsDefault)
                    {
                        stream.WriteLine($"{indent}\t\t\tdefault:");
                    }
                    var dataType = cs.DataType;
                    if (dataType is RecursiveType rec)
                    {
                        dataType = rec.ActualType;
                    }
                    if (dataType is TypeDefinition typeDef)
                    {
                        dataType = typeDef.ResolveDataType();
                    }
                    if (dataType is Sequence || dataType is ArrayType)
                    {
                        stream.WriteLine($"{indent}\t\t\t\tif (!{cs.MappedName}.SequenceEqual(other.{cs.MappedName})) return false;");
                    }
                    else if (dataType is Map)
                    {
                        stream.WriteLine($"{indent}\t\t\t\tif (!{cs.MappedName}.OrderBy(kv => kv.Key).SequenceEqual(other.{cs.MappedName}.OrderBy(kv => kv.Key))) return false;");
                    }
                    else
                    {
                        stream.WriteLine($"{indent}\t\t\t\tif (!{cs.MappedName}.Equals(other.{cs.MappedName})) return false;");
                    }
                    stream.WriteLine($"{indent}\t\t\t\tbreak;");
                }
            }
            stream.WriteLine($"{indent}\t\t}}");
            stream.WriteLine($"{indent}\t\treturn true;");
            stream.WriteLine($"{indent}\t}}");
            stream.WriteLine();
            stream.WriteLine($"{indent}\tpublic {Discriminator.MappedType} _Discriminator {{ get; private set; }}");
            stream.WriteLine();
            if (!HasExplicitDefault)
            {
                PrintSetDefault(indent + "\t", stream);
            }
            foreach (IDLSymbol symbol in NamingScope.Symbols.Values)
            {
                if (symbol is CaseStatement cs)
                {
                    var fieldName = "_" + Utils.ToCamelCase(cs.MappedName);
                    stream.WriteLine($"{indent}\tprivate {cs.DataType.MappedType} {fieldName};");
                    stream.WriteLine($"{indent}\tpublic {cs.DataType.MappedType} {cs.MappedName}");
                    stream.WriteLine($"{indent}\t{{");
                    // A default member is inactive only when another member matches.
                    var inactive = cs.IsDefault
                        ? string.Join(" || ", Cases.Where(c => c != cs).SelectMany(c => c.CaseLabels)
                            .Select(label => $"_Discriminator == {LabelValue(label)}"))
                        : string.Join(" && ", cs.CaseLabels.Select(label => $"_Discriminator != {LabelValue(label)}"));
                    stream.WriteLine($"{indent}\t\tget");
                    stream.WriteLine($"{indent}\t\t{{");
                    if (inactive.Length > 0)
                    {
                        stream.WriteLine($"{indent}\t\t\tif ({inactive}) throw new System.InvalidOperationException();");
                    }
                    stream.WriteLine($"{indent}\t\t\treturn {fieldName};");
                    stream.WriteLine($"{indent}\t\t}}");
                    stream.WriteLine($"{indent}\t\tset");
                    stream.WriteLine($"{indent}\t\t{{");
                    if (inactive.Length > 0)
                    {
                        var label = cs.CaseLabels.Count > 0 ? LabelValue(cs.CaseLabels.First()) : DefaultLabel();
                        // Preserve the wire discriminator if it already selects this member.
                        var guard = cs.IsDefault || cs.CaseLabels.Count > 1 ? $"if ({inactive}) " : "";
                        stream.WriteLine($"{indent}\t\t\t{guard}_Discriminator = {label};");
                    }
                    stream.WriteLine($"{indent}\t\t\t{fieldName} = value;");                    
                    stream.WriteLine($"{indent}\t\t}}");
                    stream.WriteLine($"{indent}\t}}");
                }
            }
            stream.WriteLine($"{indent}}}");
            stream.WriteLine();
        }
    }
}
