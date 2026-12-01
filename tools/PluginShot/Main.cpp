// PluginShot: loads a VST3 like a DAW, opens its editor, saves a PNG of it.
// Usage: PluginShot.exe <out.png> <path\to\Plugin.vst3>
// (a .vst3 holding several plugins saves out.png, out-2.png, ...)
#include <juce_audio_processors/juce_audio_processors.h>
#include <juce_gui_basics/juce_gui_basics.h>
#include <vector>

bool captureWindow (void* handle, bool fromScreen, std::vector<unsigned char>& bgra, int& w, int& h);

static bool looksBlank (const std::vector<unsigned char>& px)
{
    if (px.size() < 16) return true;
    // blank = (almost) every pixel the same colour
    size_t same = 0, total = 0;
    for (size_t i = 0; i + 3 < px.size(); i += 4 * 37)
    {
        ++total;
        if (std::abs ((int) px[i] - px[0]) < 4 && std::abs ((int) px[i + 1] - px[1]) < 4 && std::abs ((int) px[i + 2] - px[2]) < 4)
            ++same;
    }
    return total == 0 || same > total * 98 / 100;
}

static bool savePng (const std::vector<unsigned char>& bgra, int w, int h, const juce::File& file)
{
    juce::Image img (juce::Image::RGB, w, h, false);
    {
        juce::Image::BitmapData bd (img, juce::Image::BitmapData::writeOnly);
        for (int y = 0; y < h; ++y)
            for (int x = 0; x < w; ++x)
            {
                auto* s = &bgra[((size_t) y * (size_t) w + (size_t) x) * 4];
                bd.setPixelColour (x, y, juce::Colour (s[2], s[1], s[0]));
            }
    }
    file.deleteFile();
    juce::FileOutputStream out (file);
    if (! out.openedOk()) return false;
    juce::PNGImageFormat png;
    return png.writeImageToStream (img, out);
}

int main (int argc, char* argv[])
{
    if (argc < 3) { std::puts ("usage: PluginShot <out.png> <plugin.vst3>"); return 2; }
    juce::ScopedJuceInitialiser_GUI init;
    const juce::File outFile { juce::String::fromUTF8 (argv[1]) };
    outFile.getParentDirectory().createDirectory();
    const juce::String path { juce::String::fromUTF8 (argv[2]) };

    juce::VST3PluginFormat fmt;
    juce::OwnedArray<juce::PluginDescription> types;
    fmt.findAllTypesForFile (types, path);
    if (types.isEmpty()) { std::printf ("no plugin found in %s\n", path.toRawUTF8()); return 3; }

    int saved = 0;
    for (auto* desc : types)
    {
        juce::String err;
        auto inst = fmt.createInstanceFromDescription (*desc, 48000.0, 512, err);
        if (inst == nullptr) { std::printf ("could not load %s: %s\n", desc->name.toRawUTF8(), err.toRawUTF8()); continue; }
        inst->enableAllBuses();
        inst->prepareToPlay (48000.0, 512);

        std::unique_ptr<juce::AudioProcessorEditor> ed (inst->createEditorIfNeeded());
        if (ed == nullptr) { std::printf ("%s has no editor\n", desc->name.toRawUTF8()); inst->releaseResources(); continue; }

        ed->setOpaque (true);
        ed->addToDesktop (0);
        ed->setTopLeftPosition (20, 20);
        ed->setVisible (true);
        ed->toFront (true);
        ed->setAlwaysOnTop (true);
        juce::MessageManager::getInstance()->runDispatchLoopUntil (3000); // let it draw (and animate a bit)

        std::vector<unsigned char> px;
        int w = 0, h = 0;
        bool ok = captureWindow (ed->getWindowHandle(), false, px, w, h) && ! looksBlank (px);
        if (! ok)
        {
            juce::MessageManager::getInstance()->runDispatchLoopUntil (1000);
            ok = captureWindow (ed->getWindowHandle(), true, px, w, h) && ! looksBlank (px);
        }

        auto file = saved == 0 ? outFile
                               : outFile.getSiblingFile (outFile.getFileNameWithoutExtension() + "-" + juce::String (saved + 1) + ".png");
        if (w > 0 && h > 0 && savePng (px, w, h, file))
        {
            std::printf ("saved %s (%dx%d)%s\n", file.getFullPathName().toRawUTF8(), w, h, ok ? "" : " [may be blank]");
            ++saved;
        }

        ed->removeFromDesktop();
        ed.reset();
        inst->releaseResources();
        inst.reset();
        juce::MessageManager::getInstance()->runDispatchLoopUntil (200);
    }
    return saved > 0 ? 0 : 1;
}
