// Light haptic feedback for UI taps.
#import <UIKit/UIKit.h>
extern "C" void IS_HapticLight() {
    dispatch_async(dispatch_get_main_queue(), ^{
        UIImpactFeedbackGenerator* g = [[UIImpactFeedbackGenerator alloc] initWithStyle:UIImpactFeedbackStyleLight];
        [g impactOccurred];
    });
}
