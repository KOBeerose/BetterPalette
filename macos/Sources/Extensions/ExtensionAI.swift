// Raycast's AI.ask (and @raycast/utils' useAI, which calls it) for extensions, answered by
// BetterPalette's own AI provider (AI.swift: Apple Intelligence on-device, Ollama, OpenAI-compatible
// or Anthropic, per Settings → AI). There is no Raycast AI: the extension's `model` is ignored and
// the configured provider answers; `creativity` is ignored too (AIChat has no temperature).
//
// bp-overlay.js sends BP/aiAsk {id, prompt, creativity, model}; the answer streams back as
// BP/aiChunk {id, text} events (deltas) and the request's reply is the whole answer, so both
// `await AI.ask(…)` and `.on("data")` work. With no provider set up, the request fails with a
// message the extension shows as its error.
//
// Test runs use the isolated settings (AI off) unless BP_AI_PROVIDER=apple (real on-device calls)
// or BP_AI_MOCK=<OpenAI-compatible base URL> is set.

import Foundation

enum ExtensionAI {
    final class Request {
        fileprivate let chat = AIChat()
        fileprivate var finished = false
        func cancel() {
            finished = true
            chat.reset()
        }
    }

    static let timeout: TimeInterval = 120

    static let notConfigured = "No AI provider is set up in BetterPalette. Pick one in Settings → AI (Apple Intelligence runs on-device, with nothing to download)."

    /// The provider an extension's prompt goes to, or nil when AI is off.
    static var provider: (provider: AIProvider, base: String, model: String)? {
        let env = ProcessInfo.processInfo.environment
        if Settings.isTestRun {
            if let mock = env["BP_AI_MOCK"], !mock.isEmpty { return (.openai, mock, "mock") }
            if env["BP_AI_PROVIDER"] == "apple" { return (.apple, "", "") }
        }
        let s = Settings.shared.data
        return s.aiProvider == .none ? nil : (s.aiProvider, s.aiBaseURL, s.aiModel)
    }

    /// Asks the configured provider. `chunk` gets each new piece of the answer; `done` the whole
    /// answer or the provider's error. Both run on the main queue.
    static func ask(_ prompt: String, chunk: @escaping (String) -> Void, done: @escaping (Result<String, Error>) -> Void) -> Request {
        let request = Request()
        // Managed settings: AI off or this provider not allowed (the chat below checks again before sending).
        if let why = Settings.shared.policy.aiBlockReason(provider?.provider ?? .none) {
            DispatchQueue.main.async { done(.failure(error(why))) }
            return request
        }
        guard let provider else {
            DispatchQueue.main.async { done(.failure(error(notConfigured))) }
            return request
        }
        if provider.provider == .apple && !AIProvider.appleAvailable {
            DispatchQueue.main.async { done(.failure(error("Apple Intelligence isn't available on this Mac (it needs macOS 26 with Apple Intelligence on). Pick another provider in Settings → AI."))) }
            return request
        }
        // Not the chat persona: extensions ask for exact formats (JSON, plain paragraphs) and parse them.
        request.chat.system = "Follow the instructions in the prompt exactly and output only what it asks for. Don't wrap the answer in Markdown code fences unless the prompt asks for Markdown."
        var sent = 0 // characters of the answer already streamed
        let started = Date()
        // Small local models sometimes run away (a list that never ends): give up after a while.
        DispatchQueue.main.asyncAfter(deadline: .now() + timeout) { [weak request] in
            guard let request, !request.finished else { return }
            ExtensionHost.log("AI: no complete answer after \(Int(timeout)) s (\(sent) chars so far), giving up")
            request.cancel()
            done(.failure(error("The AI provider didn't finish its answer within \(Int(timeout)) seconds")))
        }
        request.chat.send(prompt, override: provider) { [weak request] in
            guard let request, !request.finished else { return }
            let (answer, failure) = split(request.chat.lastAnswer)
            if answer.count > sent {
                // Apple streams snapshots, the others deltas; lastAnswer is the text so far either way.
                chunk(String(answer.dropFirst(sent)))
                sent = answer.count
            }
            guard !request.chat.isStreaming else { return }
            request.finished = true
            ExtensionHost.log("AI (\(provider.provider.rawValue)): \(answer.count) chars in \(String(format: "%.1f", Date().timeIntervalSince(started))) s\(failure.map { ", error: \($0)" } ?? "")")
            if let failure, answer.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                done(.failure(error(failure)))
            } else {
                if let failure { ExtensionHost.log("AI answer ended with an error: \(failure)") }
                done(.success(unfenced(answer, prompt: prompt)))
            }
        }
        return request
    }

    /// Small local models (Apple's included) wrap "output only JSON" answers in a ```json fence that
    /// Raycast's models leave out, and extensions then fail to parse them. When the whole answer is
    /// one fenced block and the prompt didn't ask for Markdown, return what's inside.
    static func unfenced(_ answer: String, prompt: String) -> String {
        let t = answer.trimmingCharacters(in: .whitespacesAndNewlines)
        let p = prompt.lowercased()
        guard t.hasPrefix("```"), t.hasSuffix("```"), t.count > 6, !p.contains("markdown"), !p.contains("```"),
              t.components(separatedBy: "```").count == 3, let firstNewline = t.firstIndex(of: "\n") else { return answer }
        return String(t[t.index(after: firstNewline)..<t.index(t.endIndex, offsetBy: -3)]).trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// AIChat appends provider errors to the answer as "\n\n⚠️ …": split them off.
    private static func split(_ text: String) -> (answer: String, error: String?) {
        if text.hasPrefix("⚠️ ") { return ("", String(text.dropFirst(3))) }
        guard let r = text.range(of: "\n\n⚠️ ", options: .backwards) else { return (text, nil) }
        return (String(text[..<r.lowerBound]), String(text[r.upperBound...]))
    }

    private static func error(_ message: String) -> Error {
        NSError(domain: "AI", code: 1, userInfo: [NSLocalizedDescriptionKey: message])
    }
}
