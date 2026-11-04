// Injected into the hidden filming clients (scripts/film_route.py, DYLD_INSERT_LIBRARIES): they must never take the
// focus from whoever is using the Mac. SDL's Cocoa code shows and raises the window whatever SDL_MAC_BACKGROUND_APP says,
// so here the app stays an accessory app, never activates, and its windows never come on screen.
#import <AppKit/AppKit.h>
#import <objc/runtime.h>
#include <fcntl.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>

static int logFd = -1;

static void note(const char *what) {
    if (logFd >= 0) {
        write(logFd, what, strlen(what));
        write(logFd, "\n", 1);
    }
}

#define BLOCK(name, sel) static void name(id self, SEL _cmd) { note(sel); }
#define BLOCK1(name, sel, type) static void name(id self, SEL _cmd, type arg) { note(sel); }

BLOCK(appActivate, "NSApplication activate")
BLOCK1(appActivateIgnoring, "NSApplication activateIgnoringOtherApps:", BOOL)
BLOCK(winOrderFrontRegardless, "NSWindow orderFrontRegardless")
BLOCK(winMakeKey, "NSWindow makeKeyWindow")
BLOCK(winMakeMain, "NSWindow makeMainWindow")
BLOCK1(winMakeKeyFront, "NSWindow makeKeyAndOrderFront:", id)
BLOCK1(winOrderFront, "NSWindow orderFront:", id)
static BOOL runningActivate(id self, SEL _cmd, NSUInteger options) { note("NSRunningApplication activateWithOptions:"); return NO; }
static void winOrder(id self, SEL _cmd, NSInteger place, NSInteger other) {
    note("NSWindow orderWindow:relativeTo:");
}

static BOOL (*realSetPolicy)(id, SEL, NSInteger);
static BOOL setPolicy(id self, SEL _cmd, NSInteger policy) {
    note("NSApplication setActivationPolicy:");
    return realSetPolicy(self, _cmd, NSApplicationActivationPolicyAccessory);
}

static IMP swap(Class c, const char *sel, void *to) {
    Method m = class_getInstanceMethod(c, sel_registerName(sel));
    return m ? method_setImplementation(m, (IMP)to) : NULL;
}

__attribute__((constructor)) static void quiet(void) {
    unsetenv("DYLD_INSERT_LIBRARIES");  // not for the ffmpeg the client starts
    const char *path = getenv("BOSSPILOT_QUIET_LOG");
    if (path)
        logFd = open(path, O_WRONLY | O_CREAT | O_APPEND, 0644);
    Class app = [NSApplication class], win = [NSWindow class];
    realSetPolicy = (BOOL (*)(id, SEL, NSInteger))swap(app, "setActivationPolicy:", setPolicy);
    swap(app, "activate", appActivate);
    swap(app, "activateIgnoringOtherApps:", appActivateIgnoring);
    swap([NSRunningApplication class], "activateWithOptions:", runningActivate);
    swap(win, "makeKeyAndOrderFront:", winMakeKeyFront);
    swap(win, "orderFront:", winOrderFront);
    swap(win, "orderFrontRegardless", winOrderFrontRegardless);
    swap(win, "orderWindow:relativeTo:", winOrder);
    swap(win, "makeKeyWindow", winMakeKey);
    swap(win, "makeMainWindow", winMakeMain);
    [[NSApplication sharedApplication] setActivationPolicy:NSApplicationActivationPolicyAccessory];
}
