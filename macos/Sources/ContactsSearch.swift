// Contacts: search people by name, company, email or phone; copy, email, call or FaceTime them.
// Asks for Contacts access the first time the mode opens; read-only.

import AppKit
import Contacts

struct PersonCard {
    let id: String
    let name: String
    let company: String
    let emails: [String]
    let phones: [String]
    let thumbnail: Data?
}

final class ContactsSearch {
    static let shared = ContactsSearch()
    private let store = CNContactStore()
    private(set) var people: [PersonCard] = []
    private var loading = false
    /// Contacts changed since `people` was read (`CNContactStoreDidChange`): it was read once per session, so a
    /// contact added or edited while BetterPalette ran didn't show until a restart.
    private var stale = false
    private var observer: NSObjectProtocol?

    init() {
        observer = NotificationCenter.default.addObserver(forName: .CNContactStoreDidChange, object: nil, queue: .main) { [weak self] _ in
            self?.stale = true
        }
    }

    var authorized: Bool { CNContactStore.authorizationStatus(for: .contacts) == .authorized }
    var denied: Bool { [.denied, .restricted].contains(CNContactStore.authorizationStatus(for: .contacts)) }

    /// Loads in the background, again only once the contacts changed; `done` on the main queue. The list read
    /// last shows meanwhile.
    func load(_ done: @escaping () -> Void) {
        guard !loading, !Settings.isTestRun else { return } // tests never trigger the permission prompt
        if authorized && !people.isEmpty && !stale { done(); return }
        loading = true
        stale = false
        store.requestAccess(for: .contacts) { [weak self] granted, _ in
            guard let self else { return }
            guard granted else { DispatchQueue.main.async { self.loading = false; done() }; return }
            let keys: [CNKeyDescriptor] = [CNContactFormatter.descriptorForRequiredKeys(for: .fullName), CNContactOrganizationNameKey as CNKeyDescriptor,
                                           CNContactEmailAddressesKey as CNKeyDescriptor, CNContactPhoneNumbersKey as CNKeyDescriptor,
                                           CNContactThumbnailImageDataKey as CNKeyDescriptor, CNContactIdentifierKey as CNKeyDescriptor]
            var out: [PersonCard] = []
            try? self.store.enumerateContacts(with: CNContactFetchRequest(keysToFetch: keys)) { c, _ in
                let name = CNContactFormatter.string(from: c, style: .fullName) ?? c.organizationName
                guard !name.isEmpty else { return }
                out.append(PersonCard(id: c.identifier, name: name, company: c.organizationName,
                                      emails: c.emailAddresses.map { $0.value as String }, phones: c.phoneNumbers.map { $0.value.stringValue },
                                      thumbnail: c.thumbnailImageData))
            }
            out.sort { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
            DispatchQueue.main.async { self.people = out; self.avatars = [:]; self.loading = false; done() }
        }
    }

    func search(_ query: String) -> [PersonCard] {
        let words = query.lowercased().split(separator: " ")
        guard !words.isEmpty else { return people }
        return people.filter { p in
            let hay = ([p.name, p.company] + p.emails + p.phones).joined(separator: " ").lowercased()
            return words.allSatisfy { hay.contains($0) }
        }
    }

    private var avatars: [String: NSImage] = [:]
    func avatar(_ p: PersonCard) -> NSImage? {
        if let a = avatars[p.id] { return a }
        let image: NSImage
        if let data = p.thumbnail, let photo = NSImage(data: data) {
            image = NSImage(size: NSSize(width: 22, height: 22), flipped: false) { r in
                NSBezierPath(ovalIn: r).addClip(); photo.draw(in: r); return true
            }
        } else {
            let initials = p.name.split(separator: " ").prefix(2).compactMap(\.first).map(String.init).joined()
            image = NSImage(size: NSSize(width: 22, height: 22), flipped: false) { r in
                NSColor.systemGray.setFill(); NSBezierPath(ovalIn: r).fill()
                let attrs: [NSAttributedString.Key: Any] = [.font: NSFont.systemFont(ofSize: 9, weight: .semibold), .foregroundColor: NSColor.white]
                let s = (initials as NSString).size(withAttributes: attrs)
                (initials as NSString).draw(at: NSPoint(x: r.midX - s.width / 2, y: r.midY - s.height / 2), withAttributes: attrs)
                return true
            }
        }
        avatars[p.id] = image
        return image
    }
}
