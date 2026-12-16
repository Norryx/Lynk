package com.lynk.tv

import java.io.File
import javax.xml.parsers.DocumentBuilderFactory
import org.junit.Assert.assertEquals
import org.junit.Test
import org.w3c.dom.Element

class TranslationTest {
    private fun strings(folder: String): Map<String, String> {
        val document = DocumentBuilderFactory.newInstance().newDocumentBuilder().parse(File("src/main/res/$folder/strings.xml"))
        val nodes = document.getElementsByTagName("string")
        return (0 until nodes.length).map { nodes.item(it) as Element }
            .filter { it.getAttribute("translatable") != "false" }
            .associate { it.getAttribute("name") to it.textContent }
    }

    private fun placeholders(text: String) = Regex("""%\d\$[sd]""").findAll(text).map { it.value }.sorted().toList()

    @Test
    fun czech_has_every_text_with_the_same_placeholders() {
        val english = strings("values")
        val czech = strings("values-cs")

        assertEquals(english.keys, czech.keys)
        english.forEach { (name, text) -> assertEquals(name, placeholders(text), placeholders(czech.getValue(name))) }
    }

    @Test
    fun the_language_button_goes_round_all_choices() {
        assertEquals(AppLanguage.Czech, AppLanguage.System.next())
        assertEquals(AppLanguage.System, AppLanguage.English.next())
        assertEquals(AppLanguage.System, AppLanguage.of("de"))
    }
}
