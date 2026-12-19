# ADR 005: GenAI is analysis

Status: Superseded by ADR 010. 0.5.0 removed the prompt, the GenAI reply import and the decision record.

The product works without an API key. It builds a prompt the engineer copies into a tool they choose. The prompt asks for JSON matching `genai.assessment-response.v1`.

Before the prompt is copied, the window shows the text and, when pseudonymization is on, the local map of host and DNS names. The map is not included in the prompt.

A pasted reply is untrusted. The app checks the schema, shows interpretations, recommendations, and open questions, and stores the reply only if the engineer keeps it. A recommendation enters the decision record only through accept, reject, or exception. An exception needs a note.

The model is not allowed, by this product, to emit commands for the app to run. There is no path from reply text to a process start.
