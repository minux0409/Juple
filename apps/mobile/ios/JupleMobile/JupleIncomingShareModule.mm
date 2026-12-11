#import <Foundation/Foundation.h>
#import <JupleSpecs/JupleSpecs.h>
// The generated Swift header needs the RCTAppDelegate superclass declared first in Objective-C++.
#import <React_RCTAppDelegate/RCTDefaultReactNativeFactoryDelegate.h>
// The generated Swift header declares ApnsBridge as a UNUserNotificationCenterDelegate.
#import <UserNotifications/UserNotifications.h>

#import "JupleMobile-Swift.h"

/// The JS side of links shared from other apps through the Juple Share extension (see ios/Shared/PendingShareStore.swift and
/// src/share/specs/NativeIncomingShareIOS.ts).
@interface JupleIncomingShareModule : NativeIncomingShareIOSSpecBase <NativeIncomingShareIOSSpec>
@end

/// The marker of the per-app language Juple itself wrote, so "follow the device" never removes one the person chose in iOS Settings.
static NSString *const JupleAppLanguagesOverrideKey = @"juple.appLanguagesOverride";

/// The app's own iOS language (the per-app language of iOS Settings > Juple > Language) follows the language chosen in Juple,
/// from the next launch. UIKit takes the app's text direction from it: text without an explicit alignment ("natural"), React
/// Native's native RTL flag and the system prompts. Without this an English Juple on an Arabic device was laid out left to right
/// with right-aligned text, and an Arabic Juple on a Korean device the reverse. An empty string means "follow the device": only a
/// value Juple wrote is removed.
static void JupleApplyAppLocalization(NSString *language)
{
  NSUserDefaults *defaults = NSUserDefaults.standardUserDefaults;
  NSString *bundleId = NSBundle.mainBundle.bundleIdentifier;
  if (language.length > 0) {
    if (![NSBundle.mainBundle.localizations containsObject:language]) {
      return;
    }
    [defaults setObject:@[ language ] forKey:@"AppleLanguages"];
    [defaults setObject:language forKey:JupleAppLanguagesOverrideKey];
    return;
  }
  NSString *written = [defaults stringForKey:JupleAppLanguagesOverrideKey];
  if (written == nil) {
    return;
  }
  // Only the app's own domain: objectForKey would also answer with the device's languages.
  id current = bundleId != nil ? [defaults persistentDomainForName:bundleId][@"AppleLanguages"] : nil;
  if ([current isEqual:@[ written ]]) {
    [defaults removeObjectForKey:@"AppleLanguages"];
  }
  [defaults removeObjectForKey:JupleAppLanguagesOverrideKey];
}

@implementation JupleIncomingShareModule

RCT_EXPORT_MODULE(NativeIncomingShareIOS)

+ (BOOL)requiresMainQueueSetup
{
  return NO;
}

- (void)getPendingSharesJson:(RCTPromiseResolveBlock)resolve reject:(RCTPromiseRejectBlock)reject
{
  // File coordination may wait for the extension's write: never on the JS thread's caller queue.
  dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
    resolve([JuplePendingShareStore pendingSharesJSON]);
  });
}

- (void)acknowledgePendingShare:(NSString *)id resolve:(RCTPromiseResolveBlock)resolve reject:(RCTPromiseRejectBlock)reject
{
  dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
    [JuplePendingShareStore acknowledgeWithId:id];
    resolve(nil);
  });
}

- (void)setQuickSaveOnShare:(BOOL)enabled resolve:(RCTPromiseResolveBlock)resolve reject:(RCTPromiseRejectBlock)reject
{
  [JuplePendingShareStore setQuickSaveOnShare:enabled];
  resolve(nil);
}

- (void)setAppLanguage:(NSString *)language resolve:(RCTPromiseResolveBlock)resolve reject:(RCTPromiseRejectBlock)reject
{
  [JuplePendingShareStore setAppLanguage:language];
  JupleApplyAppLocalization(language);
  resolve(nil);
}

- (std::shared_ptr<facebook::react::TurboModule>)getTurboModule:
    (const facebook::react::ObjCTurboModule::InitParams &)params
{
  return std::make_shared<facebook::react::NativeIncomingShareIOSSpecJSI>(params);
}

@end
