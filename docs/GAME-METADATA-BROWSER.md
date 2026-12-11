# Game metadata search

Open Import > Metadata from GTA V. Search works independently of the loaded vehicle.

The window contains one search field, a metadata type filter and a unified list of matching records. Choose All metadata types to search carcols, carvariations, vehicles, handling and vehiclelayouts together. Name, relevant model/label references, modkit ID, file type and full archive path are searchable; multiple words must all match. Name matches are shown before matches only in references or paths. Separate source versions remain separate results, with their full path below the name and in the tooltip.

The catalog uses all supported metadata sources in the connected game archive index, without the selected vehicle's DLC/priority restriction: common/base RPFs, update.rpf, DLC packs and patch directories where supported metadata exists. It does not scan arbitrary unconnected folders or introduce a mod-loading precedence override. The initial scan is asynchronous and shows partial results. The cache keeps searchable summaries, not every decoded XML document; subsequent queries filter those summaries. Actual archive decoding is serialized, stale indexing/selection is canceled, and late responses cannot replace a newer selection.

Select a row to inspect its source. View XML is collapsed by default and shows the selected record; files without selectable records retain a whole-file result. Load into editor is available for carcols kits/carvariations with an open vehicle and asks before replacing current editor data. It does not load a different 3D model. Other types can be inspected and saved as copies. Handling editing/simulation remains detached.

Save record includes required sections/references. Positional wheel categories and layout fragments retain their whole file. The more menu contains Save entire file and read-error details. Failed files are reported without hiding readable results. Game archives are not modified. A file dialog retains a snapshot of the chosen source while it is open.

Search supports Ctrl+F. XML preview adapts its height to smaller windows. Import availability updates when a vehicle opens without requiring record reselection. Labels/help cover all seven existing interface languages. Language changes follow the application's existing restart workflow.
