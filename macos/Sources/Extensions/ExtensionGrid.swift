// Extension Grid views draw in the palette's TileGridView (TileGrid.swift): tiles with the item's
// image (or colour) and its title and subtitle underneath, in sections, laid out with Raycast's
// columns / aspectRatio / fit / inset. Only visible tiles are drawn, so only their remote images
// are fetched. This is the extension's side: its visible items as tiles.

import AppKit

extension ExtensionView: TileGridSource {
    var tileGeneration: Int { generation }
    var tileCount: Int { visible.count }

    func tile(at index: Int) -> GridTile {
        let item = visible[index]
        return GridTile(title: item.title, subtitle: item.subtitle, section: item.section, style: item.grid ?? ExtGridStyle())
    }

    func tileImage(at index: Int, side: CGFloat) -> NSImage? { gridImage(visible[index], side: side) }

    func tileColor(at index: Int) -> NSColor? {
        guard let d = visible[index].icon as? [String: Any], d["color"] != nil else { return nil }
        return ExtIcons.color(d["color"])
    }

    /// The grid's empty view (or nothing while it loads).
    var tileEmptyText: (title: String, subtitle: String)? { rows().first.map { ($0.title, $0.subtitle) } }
}
