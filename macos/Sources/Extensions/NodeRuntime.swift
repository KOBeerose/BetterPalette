// The pinned Node runtime extensions run on. Downloaded lazily the first time an extension runs,
// sha256-verified, and only bin/node is kept. The user's own node (fnm, brew, PATH) is never used.
//
// Pin: v22.23.1 darwin-arm64, the same archive and sha256 Vicinae pins
// (.examples/vicinae/CMakeLists.txt:231-235).

import CryptoKit
import Foundation

enum NodeRuntime {
    static let version = "v22.23.1"
    static let archiveSHA256 = "ef28d8fab2c0e4314522d4bb1b7173270aa3937e93b92cb7de79c112ac1fa953"
    static let archiveURL = URL(string: "https://nodejs.org/dist/v22.23.1/node-v22.23.1-darwin-arm64.tar.gz")!

    static var directory: URL { ExtensionRegistry.supportRoot.appendingPathComponent("runtime/node-\(version)") }
    static var executable: URL { directory.appendingPathComponent("node") }
    static var isInstalled: Bool { FileManager.default.isExecutableFile(atPath: executable.path) }

    enum Failure: LocalizedError {
        case download(String), checksum(String), extract(String)
        var errorDescription: String? {
            switch self {
            case .download(let s): "Node download failed: \(s)"
            case .checksum(let s): "Node archive checksum mismatch (\(s.prefix(12))…)"
            case .extract(let s): "Couldn't unpack Node: \(s)"
            }
        }
    }

    private static var waiters: [(Result<URL, Error>) -> Void] = []
    private static var progressHandlers: [(String) -> Void] = []

    /// Makes sure the runtime exists. `progress` and `done` are called on the main queue.
    /// Concurrent callers share one download.
    static func ensure(progress: @escaping (String) -> Void, done: @escaping (Result<URL, Error>) -> Void) {
        dispatchPrecondition(condition: .onQueue(.main))
        if isInstalled { done(.success(executable)); return }
        waiters.append(done)
        progressHandlers.append(progress)
        guard waiters.count == 1 else { return }
        progress("Downloading Node \(version) for extensions…")
        let delegate = DownloadDelegate { fraction in
            DispatchQueue.main.async { progressHandlers.forEach { $0("Downloading Node \(version)… \(Int(fraction * 100))%") } }
        } completion: { file, error in
            let result: Result<URL, Error>
            if let file { result = install(archive: file) } else { result = .failure(Failure.download(error?.localizedDescription ?? "no data")) }
            DispatchQueue.main.async {
                let list = waiters
                waiters = []
                progressHandlers = []
                list.forEach { $0(result) }
            }
        }
        let session = URLSession(configuration: .ephemeral, delegate: delegate, delegateQueue: nil)
        session.downloadTask(with: archiveURL).resume()
        session.finishTasksAndInvalidate()
    }

    /// Verifies and unpacks bin/node. Runs on the download delegate's queue (off the main thread).
    private static func install(archive: URL) -> Result<URL, Error> {
        let fm = FileManager.default
        defer { try? fm.removeItem(at: archive) }
        guard let digest = sha256(of: archive) else { return .failure(Failure.checksum("unreadable")) }
        guard digest == archiveSHA256 else { return .failure(Failure.checksum(digest)) }
        let work = fm.temporaryDirectory.appendingPathComponent("bp-node-\(UUID().uuidString)")
        defer { try? fm.removeItem(at: work) }
        do {
            try fm.createDirectory(at: work, withIntermediateDirectories: true)
            let member = "node-\(version)-darwin-arm64/bin/node"
            let tar = Process()
            tar.executableURL = URL(fileURLWithPath: "/usr/bin/tar")
            tar.arguments = ["-xzf", archive.path, "-C", work.path, member]
            tar.environment = ["PATH": "/usr/bin:/bin"]
            try tar.run()
            tar.waitUntilExit()
            guard tar.terminationStatus == 0 else { return .failure(Failure.extract("tar exited \(tar.terminationStatus)")) }
            try fm.createDirectory(at: directory, withIntermediateDirectories: true)
            let staged = directory.appendingPathComponent("node.partial")
            try? fm.removeItem(at: staged)
            try fm.moveItem(at: work.appendingPathComponent(member), to: staged)
            try fm.setAttributes([.posixPermissions: 0o755], ofItemAtPath: staged.path)
            try? fm.removeItem(at: executable)
            try fm.moveItem(at: staged, to: executable)
            return .success(executable)
        } catch {
            return .failure(Failure.extract(error.localizedDescription))
        }
    }

    static func sha256(of file: URL) -> String? {
        guard let handle = try? FileHandle(forReadingFrom: file) else { return nil }
        defer { try? handle.close() }
        var hasher = SHA256()
        while let chunk = try? handle.read(upToCount: 1 << 20), !chunk.isEmpty { hasher.update(data: chunk) }
        return hasher.finalize().map { String(format: "%02x", $0) }.joined()
    }

    private final class DownloadDelegate: NSObject, URLSessionDownloadDelegate {
        let onProgress: (Double) -> Void
        let completion: (URL?, Error?) -> Void
        private var lastStep = -1
        private var finished = false

        init(progress: @escaping (Double) -> Void, completion: @escaping (URL?, Error?) -> Void) {
            onProgress = progress
            self.completion = completion
        }

        func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didWriteData _: Int64, totalBytesWritten written: Int64, totalBytesExpectedToWrite total: Int64) {
            guard total > 0 else { return }
            let step = Int(Double(written) / Double(total) * 10) // report every 10%
            if step != lastStep { lastStep = step; onProgress(Double(written) / Double(total)) }
        }

        func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didFinishDownloadingTo location: URL) {
            // The temp file is deleted when this returns: move it somewhere we own first.
            let status = (downloadTask.response as? HTTPURLResponse)?.statusCode ?? 0
            guard status == 200 else { finished = true; completion(nil, Failure.download("HTTP \(status)")); return }
            let kept = FileManager.default.temporaryDirectory.appendingPathComponent("bp-node-\(UUID().uuidString).tar.gz")
            do {
                try FileManager.default.moveItem(at: location, to: kept)
                finished = true
                completion(kept, nil)
            } catch {
                finished = true
                completion(nil, error)
            }
        }

        func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
            if !finished { finished = true; completion(nil, error ?? Failure.download("cancelled")) }
        }
    }
}
