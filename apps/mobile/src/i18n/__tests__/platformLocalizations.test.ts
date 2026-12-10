import { SUPPORTED_LANGUAGES } from '..';

/** The native language lists and files are separate from src/i18n: a language added there must reach each of them. */
const fs = jest.requireActual<{ readFileSync(file: string, encoding: string): string }>('fs');
const read = (relative: string) => fs.readFileSync(`${__dirname}/../../../${relative}`, 'utf8');
const sorted = (values: readonly string[]) => [...values].sort();
const keysOf = (strings: string) => [...strings.matchAll(/^"([^"]+)" = "(.+)";\r?$/gm)].map(match => match[1]);

describe('platform localizations cover the app languages', () => {
  it('Android per-app language settings', () => {
    const listed = [...read('android/app/src/main/res/xml/locales_config.xml').matchAll(/<locale android:name="([^"]+)"/g)].map(match => match[1]);
    expect(sorted(listed)).toEqual(sorted(SUPPORTED_LANGUAGES));
    expect(read('android/app/src/main/AndroidManifest.xml')).toContain('android:localeConfig="@xml/locales_config"');
  });

  it.each(['ios/JupleMobile/Info.plist', 'ios/JupleShareExtension/Info.plist'])('%s declares them', plist => {
    const array = /<key>CFBundleLocalizations<\/key>\s*<array>([\s\S]*?)<\/array>/.exec(read(plist))![1];
    expect(sorted([...array.matchAll(/<string>([^<]+)<\/string>/g)].map(match => match[1]))).toEqual(sorted(SUPPORTED_LANGUAGES));
  });

  it.each([...SUPPORTED_LANGUAGES])('iOS %s has the permission text, every share string and its project entries', language => {
    expect(keysOf(read(`ios/JupleMobile/${language}.lproj/InfoPlist.strings`))).toEqual(['NSPhotoLibraryUsageDescription']);
    expect(sorted(keysOf(read(`ios/JupleShareExtension/${language}.lproj/Localizable.strings`))))
      .toEqual(sorted(keysOf(read('ios/JupleShareExtension/en.lproj/Localizable.strings'))));
    const project = read('ios/JupleMobile.xcodeproj/project.pbxproj');
    expect(project).toContain(`JupleMobile/${language}.lproj/InfoPlist.strings`);
    expect(project).toContain(`${language}.lproj/Localizable.strings`);
  });

  it('the app asks for no location permission (nothing uses it)', () => {
    expect(read('ios/JupleMobile/Info.plist')).not.toContain('NSLocation');
    expect(read('android/app/src/main/AndroidManifest.xml')).not.toContain('_LOCATION');
  });

  it('the share extension asks only for keys it has, and knows the same languages', () => {
    const style = read('ios/JupleShareExtension/ShareStyle.swift');
    const used = [...style.matchAll(/text\("(share\.\w+)"\)/g)].map(match => match[1]);
    expect(sorted(used)).toEqual(sorted(keysOf(read('ios/JupleShareExtension/en.lproj/Localizable.strings'))));
    const supported = /static let supported = \[([^\]]+)\]/.exec(style)![1];
    expect(sorted([...supported.matchAll(/"([^"]+)"/g)].map(match => match[1]))).toEqual(sorted(SUPPORTED_LANGUAGES));
  });
});
