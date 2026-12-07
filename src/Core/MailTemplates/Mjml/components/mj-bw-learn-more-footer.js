const { BodyComponent } = require("mjml-core");
class MjBwLearnMoreFooter extends BodyComponent {
  static dependencies = {
    // Tell the validator which tags are allowed as our component's parent
    "mj-column": ["mj-bw-learn-more-footer"],
    "mj-wrapper": ["mj-bw-learn-more-footer"],
    // Tell the validator which tags are allowed as our component's children
    "mj-bw-learn-more-footer": [],
  };

  // All attributes are optional and default to the English copy, so existing templates are unchanged.
  // Localized templates (e.g. `*.es.mjml`) override them with translated text.
  static allowedAttributes = {
    title: "string", // OPTIONAL: heading text
    description: "string", // OPTIONAL: text before the Help Center link
    "link-text": "string", // OPTIONAL: text of the Help Center link
  };

  static defaultAttributes = {
    title: "Learn more about Bitwarden",
    description: "Find user guides, product documentation, and videos on the",
    "link-text": "Bitwarden Help Center",
  };

  componentHeadStyle = (breakpoint) => {
    return `
      @media only screen and (max-width:${breakpoint}) {
        .mj-bw-learn-more-footer-responsive-img {
          display: none !important;
        }
      }
    `;
  };

  render() {
    return this.renderMJML(
      `
      <mj-section border-radius="0px 0px 4px 4px" background-color="#F3F6F9">
        <mj-column width="70%">
          <mj-text line-height="24px">
            <p style="font-size: 18px; line-height: 28px; font-weight: 500; margin-top: 0px;">
              ${this.getAttribute("title")}
            </p>
            ${this.getAttribute("description")}
            <a href="https://bitwarden.com/help/" class="link"> ${this.getAttribute("link-text")}</a>.
          </mj-text>
        </mj-column>
        <mj-column width="30%">
          <mj-image
            src="https://assets.bitwarden.com/email/v1/spot-community.png"
            css-class="mj-bw-learn-more-footer-responsive-img"
            width="94px"
          />
        </mj-column>
      </mj-section>
    `,
    );
  }
}

module.exports = MjBwLearnMoreFooter;
