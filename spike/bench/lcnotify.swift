// Posts a distributed notification: lcnotify <name>. Used to show or hide the spike from outside.
import Foundation
DistributedNotificationCenter.default().postNotificationName(.init(CommandLine.arguments[1]), object: nil, userInfo: nil, deliverImmediately: true)
