# API documentation (XML comments)

Most public types and members in src/DeskDancer carry XML doc comments written
to explain why the code is the way it is, in plain full sentences. The .NET XML
documentation file generated from them is committed at docs/api/DeskDancer.xml
(841 documented members at the time of writing: 81 types, 407 methods, 168
properties, 181 fields and 4 events).

## Using it

- Search the XML by member name (for example M:DeskDancer.Engine.MateBrain.Update
  or P:DeskDancer.Settings.Debug) to find the intended contract of a type
  without opening the file, then read the source for the implementation.
- The XML is a snapshot. The comments in the C# sources are the source of
  truth; if the two disagree, trust the source and regenerate.

## Regenerating

No project or code change is needed; pass the properties on the command line:

    dotnet build src/DeskDancer -p:GenerateDocumentationFile=true

then copy the emitted DeskDancer.xml (under the build output folder) to
docs/api/DeskDancer.xml. Regenerate it in the same pull request whenever
public APIs change. Comment-only edits to existing XML comments are the way to
improve coverage from here on; the generation step itself never requires code
changes. The build reports CS1591 warnings for publicly visible members that
have no comment yet; reducing that count is welcome but is not required for a
build to pass (TreatWarningsAsErrors is false).
