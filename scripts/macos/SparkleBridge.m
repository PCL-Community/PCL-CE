#import <Cocoa/Cocoa.h>
#import <Sparkle/Sparkle.h>

typedef void (*PclCallback)(int event, double progress);
typedef void (^Choice)(SPUUserUpdateChoice);

@interface PclSparkleDriver : NSObject <SPUUserDriver, SPUUpdaterDelegate>

@property(nonatomic, strong) SPUUpdater *updater;
@property(nonatomic, copy) NSString *feed;
@property(nonatomic, copy) NSString *archive;
@property(nonatomic, copy) NSString *build;
@property(nonatomic, copy) NSString *signature;
@property(nonatomic, copy) Choice install;
@property(nonatomic, copy) dispatch_block_t cancel;
@property(nonatomic) PclCallback callback;
@property(nonatomic) PclCallback stopping;
@property(nonatomic) uint64_t length;
@property(nonatomic) uint64_t received;
@property(nonatomic) BOOL restart;

@end

@implementation PclSparkleDriver

- (void)fail {
    PclCallback callback = self.callback;

    self.callback = NULL;
    self.install = nil;
    self.cancel = nil;

    if (callback) {
        callback(-1, 0);
    }
}

- (BOOL)accepts:(SUAppcastItem *)item {
    NSDictionary *enclosure = item.propertiesDictionary[@"enclosure"];

    return self.callback
        && [item.versionString isEqualToString:self.build]
        && [item.fileURL.absoluteString isEqualToString:self.archive]
        && item.contentLength == self.length
        && !item.informationOnlyUpdate
        && [item.installationType isEqualToString:@"application"]
        && [enclosure isKindOfClass:NSDictionary.class]
        && [self.signature isEqual:enclosure[@"sparkle:edSignature"]];
}

- (NSString *)feedURLStringForUpdater:(SPUUpdater *)updater {
    return self.feed;
}

- (BOOL)updaterShouldPromptForPermissionToCheckForUpdates:(SPUUpdater *)updater {
    return NO;
}

- (BOOL)updater:(SPUUpdater *)updater
    shouldDownloadReleaseNotesForUpdate:(SUAppcastItem *)item {
    return NO;
}

- (BOOL)updaterShouldRelaunchApplication:(SPUUpdater *)updater {
    return self.restart;
}

- (BOOL)updater:(SPUUpdater *)updater
    shouldProceedWithUpdate:(SUAppcastItem *)item
               updateCheck:(SPUUpdateCheck)check
                     error:(NSError **)error {
    if ([self accepts:item]) {
        return YES;
    }

    if (error) {
        *error = [NSError errorWithDomain:@"cc.pclc.pcl-ce" code:1 userInfo:nil];
    }

    [self fail];
    return NO;
}

- (void)showUpdatePermissionRequest:(SPUUpdatePermissionRequest *)request
                              reply:(void (^)(SUUpdatePermissionResponse *))reply {
    reply([[SUUpdatePermissionResponse alloc] initWithAutomaticUpdateChecks:NO
                                                          sendSystemProfile:NO]);
}

- (void)showUserInitiatedUpdateCheckWithCancellation:(dispatch_block_t)cancellation {
    if (self.callback) {
        self.cancel = cancellation;
    } else {
        cancellation();
    }
}

- (void)showUpdateFoundWithAppcastItem:(SUAppcastItem *)item
                                 state:(SPUUserUpdateState *)state
                                 reply:(Choice)reply {
    self.cancel = nil;

    if (![self accepts:item]) {
        reply(SPUUserUpdateChoiceSkip);
        [self fail];
    } else if (state.stage == SPUUserUpdateStageInstalling) {
        [self showReadyToInstallAndRelaunch:reply];
    } else {
        reply(SPUUserUpdateChoiceInstall);
    }
}

- (void)showUpdateReleaseNotesWithDownloadData:(SPUDownloadData *)data {}

- (void)showUpdateReleaseNotesFailedToDownloadWithError:(NSError *)error {}

- (void)showUpdateNotFoundWithError:(NSError *)error
                     acknowledgement:(dispatch_block_t)done {
    [self fail];
    done();
}

- (void)showUpdaterError:(NSError *)error
         acknowledgement:(dispatch_block_t)done {
    [self fail];
    done();
}

- (void)showDownloadInitiatedWithCancellation:(dispatch_block_t)cancel {
    if (self.callback) {
        self.cancel = cancel;
    } else {
        cancel();
    }
}

- (void)showDownloadDidReceiveExpectedContentLength:(uint64_t)length {}

- (void)showDownloadDidReceiveDataOfLength:(uint64_t)length {
    self.received += length;

    if (self.callback) {
        self.callback(0, MIN(0.89, 0.89 * self.received / self.length));
    }
}

- (void)showDownloadDidStartExtractingUpdate {
    self.cancel = nil;

    if (self.callback) {
        self.callback(0, 0.9);
    }
}

- (void)showExtractionReceivedProgress:(double)progress {
    if (self.callback) {
        self.callback(0, 0.90 + 0.09 * progress);
    }
}

- (void)showReadyToInstallAndRelaunch:(Choice)reply {
    if (!self.callback) {
        reply(SPUUserUpdateChoiceSkip);
        return;
    }

    self.install = reply;
    self.callback(1, 1);
}

- (void)showInstallingUpdateWithApplicationTerminated:(BOOL)terminated
                       retryTerminatingApplication:(dispatch_block_t)retry {}

- (void)showUpdateInstalledAndRelaunched:(BOOL)relaunched
                          acknowledgement:(dispatch_block_t)done {
    done();
}

- (void)dismissUpdateInstallation {
    [self fail];
}

- (void)updater:(SPUUpdater *)updater
    didFinishUpdateCycleForUpdateCheck:(SPUUpdateCheck)check
                                error:(NSError *)error {
    PclCallback stopping = self.stopping;
    self.stopping = NULL;

    if (stopping) {
        stopping(-2, 0);
    } else {
        [self fail];
    }
}

@end

static PclSparkleDriver *driver;

int64_t pcl_sparkle_build(void) {
    return [[NSBundle.mainBundle objectForInfoDictionaryKey:@"CFBundleVersion"] longLongValue];
}

int pcl_sparkle_begin(
    const char *feed,
    const char *archive,
    const char *build,
    const char *signature,
    int64_t length,
    PclCallback callback) {
    if (!NSThread.isMainThread || driver.updater.sessionInProgress || length <= 0) {
        return 0;
    }

    if (!driver) {
        driver = [PclSparkleDriver new];

        NSBundle *app = NSBundle.mainBundle;

        driver.updater = [[SPUUpdater alloc] initWithHostBundle:app
                                              applicationBundle:app
                                                     userDriver:driver
                                                       delegate:driver];

        if (![driver.updater startUpdater:NULL]) {
            driver = nil;
            return 0;
        }
    }

    if (!driver.updater.canCheckForUpdates) {
        return 0;
    }

    driver.feed = @(feed);
    driver.archive = @(archive);
    driver.build = @(build);
    driver.signature = @(signature);
    driver.length = length;
    driver.received = 0;
    driver.restart = NO;
    driver.callback = callback;

    [driver.updater checkForUpdates];

    return 1;
}

int pcl_sparkle_finish(int action) {
    if (!NSThread.isMainThread) {
        return 0;
    }

    Choice reply = driver.install;
    dispatch_block_t cancel = driver.cancel;

    if (action < 0) {
        driver.stopping = driver.callback;
    }

    driver.callback = NULL;
    driver.install = nil;
    driver.cancel = nil;
    driver.restart = action == 1;

    if (reply) {
        reply(action < 0 ? SPUUserUpdateChoiceSkip : SPUUserUpdateChoiceInstall);
    } else if (action < 0 && cancel) {
        cancel();
    }

    return reply != nil;
}